using Microsoft.Win32;

namespace MHCommander;

/// <summary>
/// One F4 rule: files matching <see cref="Masks"/> (<c>*.txt *.htm</c>, the same masks as
/// the filter) open in <see cref="Program"/>. <see cref="Arguments"/> may carry <c>%1</c>
/// for the file; empty means the quoted path goes at the end.
/// </summary>
internal sealed record EditorRule(string Masks, string Program, string Arguments);

/// <summary>
/// Which program F4 starts for a file - Total Commander's "internal associations" for
/// the Edit action. The rules are tried in order and the first mask that fits wins;
/// a file no rule catches goes to <see cref="Settings.Editor"/>, Notepad by default.
/// </summary>
internal static class Editors
{
    public static (string Program, string Arguments) For(string path)
    {
        var i = RuleFor(Settings.EditorRules, Path.GetFileName(path));
        if (i < 0) return (Resolve(Environment.ExpandEnvironmentVariables(Settings.Editor)), Quote(path));
        var rule = Settings.EditorRules[i];
        return (Resolve(Environment.ExpandEnvironmentVariables(rule.Program)), Arguments(rule.Arguments, path));
    }

    /// <summary>
    /// A bare program name (<c>notepad.exe</c>, <c>code</c>) made into a full path: the
    /// Windows folders, PATH, then App Paths. Left to the shell as a bare name, it would be
    /// looked for in the working directory first - the folder of the file being edited, so
    /// a notepad.exe planted in a downloaded folder would run instead of the real one.
    /// Unchanged when it is a path already or cannot be found.
    /// </summary>
    public static string Resolve(string program)
    {
        var name = program.Trim().Trim('"');
        if (name.Length == 0 || name.IndexOfAny(new[] { '\\', '/', ':' }) >= 0) return program;
        if (Path.GetExtension(name).Length == 0) name += ".exe";

        var places = new List<string> { Environment.SystemDirectory, Environment.GetFolderPath(Environment.SpecialFolder.Windows) };
        places.AddRange((Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(';').Select(p => p.Trim().Trim('"'))
            .Where(p => p.Length > 0 && Path.IsPathRooted(p)));   // a relative entry would be the current folder again
        foreach (var place in places)
        {
            try
            {
                var full = Path.Combine(Environment.ExpandEnvironmentVariables(place), name);
                if (File.Exists(full)) return full;
            }
            catch
            {
                // a malformed PATH entry is skipped
            }
        }

        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            try
            {
                using var key = hive.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths\" + name);
                if (key?.GetValue(null) is string found && File.Exists(found.Trim('"'))) return found.Trim('"');
            }
            catch
            {
                // a key we may not read is the same as one that is not there
            }
        }
        return program;
    }

    /// <summary>Index of the first rule whose mask fits the name, -1 when none does.</summary>
    public static int RuleFor(IReadOnlyList<EditorRule> rules, string fileName)
    {
        for (var i = 0; i < rules.Count; i++)
        {
            var rule = rules[i];
            if (rule.Program.Length == 0 || rule.Masks.Length == 0) continue;
            if (Wildcard.ToRegex(rule.Masks).IsMatch(fileName)) return i;
        }
        return -1;
    }

    /// <summary><c>%1</c> becomes the quoted path - also when it was quoted already.</summary>
    private static string Arguments(string template, string path)
    {
        if (template.Length == 0) return Quote(path);
        if (template.IndexOf("%1", StringComparison.Ordinal) < 0) return template + " " + Quote(path);
        return template.Replace("\"%1\"", "%1").Replace("%1", Quote(path));
    }

    private static string Quote(string path) => "\"" + path + "\"";

    /// <summary>
    /// A text editor that is installed, to offer when a rule is added: the ones that
    /// register an App Paths entry (UltraEdit, Notepad++, EmEditor, ...). Null when none is.
    /// </summary>
    public static string? Suggest()
    {
        foreach (var exe in new[] { "uedit64.exe", "uedit32.exe", "uestudio.exe", "notepad++.exe",
                                    "EmEditor.exe", "sublime_text.exe", "Code.exe" })
        {
            foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
            {
                try
                {
                    using var key = hive.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths\" + exe);
                    if (key?.GetValue(null) is string found && File.Exists(found.Trim('"'))) return found.Trim('"');
                }
                catch
                {
                    // a key we may not read is the same as one that is not there
                }
            }
        }
        return null;
    }

    /// <summary>The program's own name for the status line - "Uedit32", "notepad".</summary>
    public static string ShortName(string program) => Path.GetFileNameWithoutExtension(program.Trim('"'));
}

/// <summary>
/// Right-click → Editors for F4. The default editor on top, the rules underneath. Works
/// on a copy; nothing reaches <see cref="Settings"/> until OK, so Cancel takes it all back.
/// Keys in the list: Insert adds, F2 or a double click edits, Del removes, Ctrl+Up / Down move.
/// </summary>
internal sealed class EditorsForm : ThemedForm
{
    private readonly TextBox _default = new();
    private readonly ListBox _list = new();
    private readonly List<EditorRule> _items;
    private readonly Button _edit, _delete, _up, _down;
    private readonly Label _empty = new();
    private readonly Label _fileLine = new();
    private readonly string? _fileName;

    public string DefaultEditor => _default.Text.Trim().Trim('"');
    public IReadOnlyList<EditorRule> Rules => _items;

    /// <param name="currentFile">The file under the cursor - the dialog says which editor it gets, and Add offers its type.</param>
    public EditorsForm(string defaultEditor, IEnumerable<EditorRule> rules, string? currentFile)
    {
        _items = rules.ToList();
        _fileName = string.IsNullOrEmpty(currentFile) ? null : Path.GetFileName(currentFile);

        Text = "Editors for F4";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = MaximizeBox = false;
        ShowIcon = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(640, 420);
        BackColor = Theme.Plane;
        Font = Theme.UiFont;
        KeyPreview = true;

        var defaultCaption = Dialogs.Caption("Default editor - for every file no rule below catches:", 14, 14);
        Dialogs.StyleBox(_default);
        _default.Text = defaultEditor;
        _default.SetBounds(14, 36, 506, 24);
        _default.TextChanged += (_, _) => UpdateFileLine();
        var browse = Dialogs.Button("Browse...", 530, 34, 96);
        browse.Click += (_, _) => { if (Dialogs.PickProgram(this, _default.Text) is { } p) _default.Text = p; };

        var rulesCaption = Dialogs.Caption("Rules - the first mask that fits the file name wins:", 14, 76);
        var frame = new Panel { BackColor = Theme.SurfaceLine, Padding = new Padding(1) };
        frame.SetBounds(14, 98, 506, 232);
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

        // an empty list says what it is for instead of just being empty
        _empty.Dock = DockStyle.Fill;
        _empty.TextAlign = ContentAlignment.MiddleCenter;
        _empty.BackColor = Theme.Surface;
        _empty.ForeColor = Theme.Muted;
        _empty.Padding = new Padding(24, 0, 24, 0);
        _empty.Text = "No rules yet - every file opens in the default editor above.\r\n\r\nAdd... gives a file type its own editor, e.g. *.txt to UltraEdit.";
        _empty.Click += (_, _) => AddNew();
        frame.Controls.Add(_empty);
        _empty.BringToFront();

        // what F4 would do with the file under the cursor, right now
        _fileLine.SetBounds(14, 340, 612, 22);
        _fileLine.AutoEllipsis = true;
        _fileLine.ForeColor = Theme.Ink;

        var add = Side("Add...", 98, AddNew);
        _edit = Side("Edit...", 134, EditSelected);
        _delete = Side("Delete", 170, DeleteSelected);
        _up = Side("Move up", 220, () => Shift(-1));
        _down = Side("Move down", 256, () => Shift(1));

        var hint = new Label
        {
            Text = "Ins adds, F2 edits, Del removes, Ctrl+Up / Down moves",
            ForeColor = Theme.Muted,
            Font = Theme.SmallFont,
            AutoSize = true
        };
        hint.SetBounds(14, 384, 0, 0);

        var ok = Dialogs.Button("OK", 446, 378, 84);
        ok.DialogResult = DialogResult.OK;
        var cancel = Dialogs.Button("Cancel", 542, 378, 84);
        cancel.DialogResult = DialogResult.Cancel;

        Controls.AddRange(new Control[] { defaultCaption, _default, browse, rulesCaption, frame, add, _edit, _delete, _up, _down, _fileLine, hint, ok, cancel });
        AcceptButton = ok;
        CancelButton = cancel;
        // start on the rule the file under the cursor falls under
        Fill(_fileName != null ? Math.Max(0, Editors.RuleFor(_items, _fileName)) : 0);
    }

    private Button Side(string text, int top, Action action)
    {
        var b = Dialogs.Button(text, 530, top, 96);
        b.Click += (_, _) => { action(); _list.Focus(); };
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
        foreach (var r in _items) _list.Items.Add(r);
        _list.EndUpdate();
        if (_items.Count > 0) _list.SelectedIndex = Math.Max(0, Math.Min(select, _items.Count - 1));
        _empty.Visible = _items.Count == 0;
        UpdateButtons();
        UpdateFileLine();
    }

    /// <summary>"a.txt  ->  uedit32 (rule 1)" - follows every change in the dialog before OK.</summary>
    private void UpdateFileLine()
    {
        if (_fileName == null) { _fileLine.Text = string.Empty; return; }
        var i = Editors.RuleFor(_items, _fileName);
        _fileLine.Text = i >= 0
            ? $"F4 on {_fileName}  ->  {Editors.ShortName(_items[i].Program)}   (rule {i + 1}: {_items[i].Masks})"
            : $"F4 on {_fileName}  ->  {Editors.ShortName(DefaultEditor.Length > 0 ? DefaultEditor : "notepad")}   (default editor - no rule for it yet)";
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
        // the first rule is almost always the text files - offer them with an editor that is installed
        var start = new EditorRule(SuggestMasks(), Editors.Suggest() ?? string.Empty, string.Empty);
        using var dialog = new EditorRuleDialog("Add rule", start);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var at = _list.SelectedIndex >= 0 ? _list.SelectedIndex + 1 : _items.Count;
        _items.Insert(at, dialog.Result);
        Fill(at);
    }

    /// <summary>
    /// The type of the file under the cursor when no rule catches it yet - that is what
    /// the user came for; otherwise, for the very first rule, the usual text files.
    /// </summary>
    private string SuggestMasks()
    {
        var ext = _fileName != null ? Path.GetExtension(_fileName) : string.Empty;
        if (ext.Length > 1 && Editors.RuleFor(_items, _fileName!) < 0) return "*" + ext.ToLowerInvariant();
        return _items.Count == 0 ? "*.txt *.htm *.html *.xml *.ini *.log" : string.Empty;
    }

    private void EditSelected()
    {
        var i = _list.SelectedIndex;
        if (i < 0) return;
        using var dialog = new EditorRuleDialog("Edit rule", _items[i]);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        _items[i] = dialog.Result;
        Fill(i);
    }

    private void DeleteSelected()
    {
        var i = _list.SelectedIndex;
        if (i < 0) return;
        _items.RemoveAt(i);   // no question - Cancel on this dialog takes it back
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
        var rule = _items[e.Index];
        var selected = (e.State & DrawItemState.Selected) != 0;

        using (var back = new SolidBrush(selected ? (_list.Focused ? Theme.CursorFill : Theme.CursorIdle) : Theme.Surface))
            e.Graphics.FillRectangle(back, e.Bounds);

        var pad = LogicalToDeviceUnits(8);
        var top = LogicalToDeviceUnits(4);
        var line = TextRenderer.MeasureText("Xg", Theme.UiBold).Height;
        const TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.NoPrefix
                                      | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;

        var width = e.Bounds.Width - 2 * pad;
        TextRenderer.DrawText(e.Graphics, rule.Masks, Theme.UiBold,
            new Rectangle(e.Bounds.X + pad, e.Bounds.Y + top, width, line), Theme.DirText, flags);
        var program = rule.Arguments.Length > 0 ? rule.Program + "   " + rule.Arguments : rule.Program;
        TextRenderer.DrawText(e.Graphics, program, Theme.SmallFont,
            new Rectangle(e.Bounds.X + pad, e.Bounds.Y + top + line, width, e.Bounds.Height - top - line),
            Theme.SurfaceDim, flags | TextFormatFlags.PathEllipsis);
    }
}

/// <summary>One rule: which files, which program, and how it gets the file.</summary>
internal sealed class EditorRuleDialog : ThemedForm
{
    private readonly TextBox _masks = new();
    private readonly TextBox _program = new();
    private readonly TextBox _arguments = new();

    public EditorRule Result => new(_masks.Text.Trim(), _program.Text.Trim().Trim('"'), _arguments.Text.Trim());

    public EditorRuleDialog(string title, EditorRule initial)
    {
        Text = title;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = MaximizeBox = false;
        ShowIcon = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(560, 262);
        BackColor = Theme.Plane;
        Font = Theme.UiFont;

        foreach (var box in new[] { _masks, _program, _arguments }) Dialogs.StyleBox(box);
        _masks.Text = initial.Masks;
        _masks.SetBounds(14, 36, 532, 24);
        _program.Text = initial.Program;
        _program.SetBounds(14, 98, 426, 24);
        _arguments.Text = initial.Arguments;
        _arguments.SetBounds(14, 160, 532, 24);

        var browse = Dialogs.Button("Browse...", 450, 96, 96);
        browse.Click += (_, _) => { if (Dialogs.PickProgram(this, _program.Text) is { } p) _program.Text = p; };

        var ok = Dialogs.Button("OK", 366, 218, 84);
        ok.Click += (_, _) => Confirm();
        var cancel = Dialogs.Button("Cancel", 462, 218, 84);
        cancel.DialogResult = DialogResult.Cancel;

        Controls.AddRange(new Control[]
        {
            Dialogs.Caption("Files - masks with a space between them, e.g. *.txt *.htm *.html:", 14, 14), _masks,
            Dialogs.Caption("Program:", 14, 76), _program, browse,
            Dialogs.Caption("Parameters - %1 is the file; leave empty and the file goes at the end:", 14, 138), _arguments,
            ok, cancel
        });
        AcceptButton = ok;
        CancelButton = cancel;
    }

    private void Confirm()
    {
        var r = Result;
        if (r.Masks.Length == 0) { _masks.Focus(); return; }
        if (r.Program.Length == 0) { _program.Focus(); return; }
        var exe = Environment.ExpandEnvironmentVariables(r.Program);
        if (Path.IsPathRooted(exe) && !File.Exists(exe))
        {
            var answer = MessageBox.Show(this, $"\"{r.Program}\" is not there. Keep it anyway?",
                Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes) { _program.Focus(); return; }
        }
        DialogResult = DialogResult.OK;
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _masks.Focus();
        _masks.SelectAll();
    }
}

/// <summary>The pieces the small dialogs are built from, in the house style.</summary>
internal static class Dialogs
{
    public static Label Caption(string text, int left, int top)
    {
        var l = new Label { Text = text, ForeColor = Theme.Muted, AutoSize = true };
        l.SetBounds(left, top, 0, 0);
        return l;
    }

    public static void StyleBox(TextBox box)
    {
        box.BackColor = Theme.ButtonFace;
        box.ForeColor = Theme.Ink;
        box.BorderStyle = BorderStyle.FixedSingle;
    }

    public static Button Button(string text, int left, int top, int width)
    {
        var b = new ThemeButton { Text = text };
        b.SetBounds(left, top, width, 28);
        return b;
    }

    /// <summary>Browse for a program; starts where the current one is, else in Program Files.</summary>
    public static string? PickProgram(IWin32Window owner, string current)
    {
        using var pick = new OpenFileDialog
        {
            Title = "Choose the program",
            Filter = "Programs (*.exe)|*.exe|All files (*.*)|*.*",
            CheckFileExists = true
        };
        var now = Environment.ExpandEnvironmentVariables(current.Trim().Trim('"'));
        var folder = Path.IsPathRooted(now) ? Path.GetDirectoryName(now) : null;
        pick.InitialDirectory = folder != null && Directory.Exists(folder)
            ? folder
            : Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        return pick.ShowDialog(owner) == DialogResult.OK ? pick.FileName : null;
    }
}
