namespace MHCommander;

/// <summary>
/// Ctrl+D → Edit favorites. Works on a copy of the list; nothing reaches
/// <see cref="Settings.Favorites"/> until OK, so Cancel really takes everything back.
/// Keys: Insert adds, F2 or a double click edits, Del removes, Ctrl+Up / Ctrl+Down move.
/// </summary>
internal sealed class FavoritesForm : ThemedForm
{
    private readonly ListBox _list = new();
    private readonly List<Favorite> _items;
    private readonly string _currentFolder;
    private readonly Button _edit, _delete, _up, _down;

    /// <summary>The edited list - read it after OK.</summary>
    public IReadOnlyList<Favorite> Items => _items;

    public FavoritesForm(IEnumerable<Favorite> favorites, string currentFolder)
    {
        _items = favorites.ToList();
        _currentFolder = currentFolder;

        Text = "Favorite folders";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = MaximizeBox = false;
        ShowIcon = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(620, 360);
        BackColor = Theme.Plane;
        Font = Theme.UiFont;
        KeyPreview = true;

        var frame = new Panel { BackColor = Theme.SurfaceLine, Padding = new Padding(1) };
        frame.SetBounds(14, 14, 480, 292);
        _list.Dock = DockStyle.Fill;
        _list.BorderStyle = BorderStyle.None;
        _list.BackColor = Theme.Surface;
        _list.ForeColor = Theme.SurfaceText;
        _list.DrawMode = DrawMode.OwnerDrawFixed;
        _list.IntegralHeight = false;
        _list.DrawItem += OnDrawItem;
        _list.DoubleClick += (_, _) => EditSelected();
        _list.SelectedIndexChanged += (_, _) => UpdateButtons();
        frame.Controls.Add(_list);

        var add = MakeButton("Add...", 14, AddNew);
        _edit = MakeButton("Edit...", 50, EditSelected);
        _delete = MakeButton("Delete", 86, DeleteSelected);
        _up = MakeButton("Move up", 136, () => Shift(-1));
        _down = MakeButton("Move down", 172, () => Shift(1));

        var ok = MakeButton("OK", 0, null);
        ok.DialogResult = DialogResult.OK;
        ok.SetBounds(426, 318, 84, 28);
        var cancel = MakeButton("Cancel", 0, null);
        cancel.DialogResult = DialogResult.Cancel;
        cancel.SetBounds(522, 318, 84, 28);

        var hint = new Label
        {
            Text = "Ins adds, F2 edits, Del removes, Ctrl+Up / Down moves",
            ForeColor = Theme.Muted,
            Font = Theme.SmallFont,
            AutoSize = true
        };
        hint.SetBounds(14, 324, 0, 0);

        Controls.AddRange(new Control[] { frame, add, _edit, _delete, _up, _down, hint, ok, cancel });
        AcceptButton = ok;
        CancelButton = cancel;

        Fill(0);
    }

    private Button MakeButton(string text, int top, Action? action)
    {
        var b = new ThemeButton
        {
            Text = text,
            FlatStyle = FlatStyle.Flat,
            BackColor = Theme.ButtonFace,
            ForeColor = Theme.Ink
        };
        b.FlatAppearance.BorderColor = Theme.ButtonEdge;
        b.SetBounds(506, top, 100, 28);
        if (action != null) b.Click += (_, _) => { action(); _list.Focus(); };
        return b;
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        // two lines per row - measured from the fonts after the DPI scaling, never guessed
        _list.ItemHeight = TextRenderer.MeasureText("Xg", Theme.UiBold).Height
                           + TextRenderer.MeasureText("Xg", Theme.SmallFont).Height
                           + LogicalToDeviceUnits(8);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _list.Focus();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!_list.Focused) return;
        switch (e.KeyData)
        {
            case Keys.Insert: AddNew(); break;
            case Keys.F2: EditSelected(); break;
            case Keys.Delete: DeleteSelected(); break;
            case Keys.Control | Keys.Up: Shift(-1); break;
            case Keys.Control | Keys.Down: Shift(1); break;
            default: return;
        }
        e.Handled = e.SuppressKeyPress = true;
    }

    private void Fill(int select)
    {
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var f in _items) _list.Items.Add(f);
        _list.EndUpdate();
        if (_items.Count > 0) _list.SelectedIndex = Math.Max(0, Math.Min(select, _items.Count - 1));
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        var i = _list.SelectedIndex;
        _edit.Enabled = _delete.Enabled = i >= 0;
        _up.Enabled = i > 0;
        _down.Enabled = i >= 0 && i < _items.Count - 1;
    }

    private void AddNew()
    {
        using var dialog = new FavoriteDialog("Add favorite", new Favorite(string.Empty, _currentFolder));
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var at = _list.SelectedIndex >= 0 ? _list.SelectedIndex + 1 : _items.Count;
        _items.Insert(at, dialog.Result);
        Fill(at);
    }

    private void EditSelected()
    {
        var i = _list.SelectedIndex;
        if (i < 0) return;
        using var dialog = new FavoriteDialog("Edit favorite", _items[i]);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        _items[i] = dialog.Result;
        Fill(i);
    }

    private void DeleteSelected()
    {
        var i = _list.SelectedIndex;
        if (i < 0) return;
        // no question - Cancel on this dialog takes a wrong delete back
        _items.RemoveAt(i);
        Fill(i);
    }

    private void Shift(int by)
    {
        var i = _list.SelectedIndex;
        var j = i + by;
        if (i < 0 || j < 0 || j >= _items.Count) return;
        (_items[i], _items[j]) = (_items[j], _items[i]);
        Fill(j);
    }

    private void OnDrawItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= _items.Count) return;
        var fav = _items[e.Index];
        var selected = (e.State & DrawItemState.Selected) != 0;

        using (var back = new SolidBrush(selected ? (_list.Focused ? Theme.CursorFill : Theme.CursorIdle) : Theme.Surface))
            e.Graphics.FillRectangle(back, e.Bounds);

        var pad = LogicalToDeviceUnits(8);
        var top = LogicalToDeviceUnits(4);
        var number = e.Index < 9 ? (e.Index + 1).ToString(System.Globalization.CultureInfo.CurrentCulture) : string.Empty;
        var numberWidth = TextRenderer.MeasureText("9", Theme.UiBold).Width + pad;
        var nameHeight = TextRenderer.MeasureText("Xg", Theme.UiBold).Height;

        const TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.NoPrefix
                                      | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
        TextRenderer.DrawText(e.Graphics, number, Theme.UiBold,
            new Rectangle(e.Bounds.X + pad, e.Bounds.Y + top, numberWidth, nameHeight), Theme.Accent, flags);

        var textLeft = e.Bounds.X + pad + numberWidth;
        var textWidth = e.Bounds.Width - (textLeft - e.Bounds.X) - pad;
        TextRenderer.DrawText(e.Graphics, fav.Caption, Theme.UiBold,
            new Rectangle(textLeft, e.Bounds.Y + top, textWidth, nameHeight), Theme.DirText, flags);
        TextRenderer.DrawText(e.Graphics, fav.Path, Theme.SmallFont,
            new Rectangle(textLeft, e.Bounds.Y + top + nameHeight, textWidth, e.Bounds.Height - top - nameHeight),
            Theme.SurfaceDim, flags | TextFormatFlags.PathEllipsis);
    }
}

/// <summary>Name and folder of one favorite. The name may stay empty - the folder's own name is shown then.</summary>
internal sealed class FavoriteDialog : ThemedForm
{
    private readonly TextBox _name = new();
    private readonly TextBox _path = new();

    public Favorite Result => new(_name.Text.Trim(), _path.Text.Trim().Trim('"'));

    public FavoriteDialog(string title, Favorite initial)
    {
        Text = title;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = MaximizeBox = false;
        ShowIcon = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(520, 190);
        BackColor = Theme.Plane;
        Font = Theme.UiFont;

        Label Caption(string text, int top)
        {
            var l = new Label { Text = text, ForeColor = Theme.Muted, AutoSize = true };
            l.SetBounds(14, top, 0, 0);
            return l;
        }

        foreach (var box in new[] { _name, _path })
        {
            box.BackColor = Theme.ButtonFace;
            box.ForeColor = Theme.Ink;
            box.BorderStyle = BorderStyle.FixedSingle;
        }
        _name.Text = initial.Name;
        _name.SetBounds(14, 38, 492, 24);
        _path.Text = initial.Path;
        _path.SetBounds(14, 100, 492, 24);
        _path.AutoCompleteMode = AutoCompleteMode.Suggest;
        _path.AutoCompleteSource = AutoCompleteSource.FileSystemDirectories;

        var ok = new ThemeButton { Text = "OK" };
        ok.SetBounds(328, 146, 84, 28);
        ok.Click += (_, _) => Confirm();
        var cancel = new ThemeButton { Text = "Cancel", DialogResult = DialogResult.Cancel };
        cancel.SetBounds(422, 146, 84, 28);
        foreach (var b in new[] { ok, cancel })
        {
            b.FlatStyle = FlatStyle.Flat;
            b.BackColor = Theme.ButtonFace;
            b.ForeColor = Theme.Ink;
            b.FlatAppearance.BorderColor = Theme.ButtonEdge;
        }

        Controls.AddRange(new Control[]
        {
            Caption("Name (empty = the folder's name):", 14), _name,
            Caption("Folder:", 76), _path, ok, cancel
        });
        AcceptButton = ok;
        CancelButton = cancel;
    }

    /// <summary>
    /// A folder is required. One that is not there is only questioned, not refused - a
    /// share can be offline right now and still be worth keeping.
    /// </summary>
    private void Confirm()
    {
        var path = Result.Path;
        if (path.Length == 0)
        {
            _path.Focus();
            return;
        }
        if (!NetPath.IsUnc(path) && !Directory.Exists(Environment.ExpandEnvironmentVariables(path)))
        {
            var answer = MessageBox.Show(this, $"The folder \"{path}\" does not exist. Keep it anyway?",
                Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes) { _path.Focus(); return; }
        }
        DialogResult = DialogResult.OK;
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _name.Focus();
        _name.SelectAll();
    }
}
