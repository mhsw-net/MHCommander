using System.Runtime.InteropServices;

namespace MHCommander;

/// <summary>
/// The owner-drawn list in the middle of a panel. The cursor (a single selected
/// row) and the marked set are kept apart, the way a commander behaves: arrows move the
/// cursor, Space and Insert mark.
/// </summary>
internal sealed class FileList : ListView
{
    private readonly List<FsEntry> _entries = new();
    private SortKey _sortKey = SortKey.Name;
    private bool _sortAscending = true;

    public bool PanelActive { get; set; }

    public event Action? ActivateRequested;   // Enter / double click
    public event Action? MarksChanged;

    /// <summary>Shift+F6 finished with a new name. The panel does the actual rename.</summary>
    public event Action<FsEntry, string>? RenameRequested;

    /// <summary>Files dropped on the list (from the other panel or Explorer), and whether to move them.</summary>
    public event Action<string[], bool, string?>? FilesDropped;   // paths, move, folder under the pointer

    /// <summary>Right button or Shift+F10 - the panel puts up its menu at that point.</summary>
    public event Action<Point>? MenuRequested;

    /// <summary>A character typed on the list - it belongs to the command line, as in Total Commander.</summary>
    public event Action<char>? TypedToCommandLine;

    public FileList()
    {
        View = View.Details;
        FullRowSelect = true;
        MultiSelect = false;
        HideSelection = false;
        LabelWrap = false;
        OwnerDraw = true;
        BorderStyle = BorderStyle.None;
        HeaderStyle = ColumnHeaderStyle.Clickable;
        BackColor = Theme.Surface;
        ForeColor = Theme.SurfaceText;
        Font = Theme.UiFont;
        SmallImageList = ShellIcons.Images;
        DoubleBuffered = true;
        LabelEdit = true;      // only Shift+F6 opens the editor - see OnBeforeLabelEdit
        AllowDrop = true;

        Columns.Add("Name", 260, HorizontalAlignment.Left);
        Columns.Add("Ext", 60, HorizontalAlignment.Left);
        Columns.Add("Size", 100, HorizontalAlignment.Right);
        Columns.Add("Date", 130, HorizontalAlignment.Left);
        Columns.Add("Attr", 56, HorizontalAlignment.Left);
        ApplyMetrics();
    }

    /// <summary>
    /// Sizes the fixed columns from the widest value they will ever hold, measured in the
    /// font that is actually on screen. Fixed pixel widths clip the date on a scaled
    /// display, where the same text is a third wider.
    /// </summary>
    public void ApplyMetrics()
    {
        var pad = LogicalToDeviceUnits(14);
        Columns[1].Width = Measure("wwww") + pad;                 // Ext
        // Size: a file is exact bytes in the regular font, up to a terabyte. Folder totals
        // are bold, but short - abbreviated above 1 MB - so the regular measure is the wide one.
        Columns[2].Width = Measure("999 999 999 999", Theme.UiFont) + pad;
        Columns[3].Width = Measure("2026-09-10 16:08") + pad;      // Date
        Columns[4].Width = Measure("rahs") + pad;                  // Attr
        LayoutColumns();
    }

    private int Measure(string sample, Font? font = null) =>
        TextRenderer.MeasureText(sample, font ?? Theme.UiBold).Width;   // bold is the wider case

    /// <summary>Repaints the list in the current theme.</summary>
    public void ApplyTheme()
    {
        BackColor = Theme.Surface;
        ForeColor = Theme.SurfaceText;
        ApplyScrollBarTheme();
        LayoutColumns();   // resizing a column is also what makes the header repaint
        Invalidate();
    }

    public IReadOnlyList<FsEntry> Entries => _entries;

    public FsEntry? Current =>
        SelectedIndices.Count > 0 && SelectedIndices[0] < _entries.Count ? _entries[SelectedIndices[0]] : null;

    /// <summary>Bumped by every fill - icons still coming for an older one are not wanted.</summary>
    private volatile int _iconGeneration;

    /// <summary>The rows showed the icon of their type; exes and shortcuts get their own one by one.</summary>
    private void FetchOwnIcons()
    {
        var generation = ++_iconGeneration;
        var rows = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < _entries.Count; i++)
        {
            if (!ShellIcons.NeedsOwnIcon(_entries[i])) continue;
            var path = _entries[i].FullPath;
            if (!rows.TryGetValue(path, out var list)) rows[path] = list = new List<int>();
            list.Add(i);
        }
        if (rows.Count == 0) return;

        ShellIcons.FetchOwn(this, rows.Keys.ToList(), () => generation != _iconGeneration, (path, index) =>
        {
            foreach (var row in rows[path])
                if (row < Items.Count) Items[row].ImageIndex = index;
        });
    }

    /// <summary>
    /// Fills the list. The cursor goes to <paramref name="selectName"/>; when that name is
    /// gone - it was just deleted or renamed - it falls back to the same row number, which
    /// is what keeps the cursor in place after a delete.
    /// </summary>
    public void SetEntries(IEnumerable<FsEntry> entries, string? selectName, int fallbackIndex = 0)
    {
        _loadingText = null;   // real rows replace the placeholder
        BeginUpdate();
        try
        {
            Items.Clear();
            _entries.Clear();
            _entries.AddRange(entries);

            foreach (var e in _entries)
            {
                var item = new ListViewItem(e.IsParent ? ".." : e.NamePart) { ImageIndex = ShellIcons.IndexFor(e) };
                item.SubItems.Add(e.ExtPart);
                item.SubItems.Add(e.SizeText);
                item.SubItems.Add(e.DateText);
                item.SubItems.Add(e.AttrText);
                Items.Add(item);
            }
        }
        finally
        {
            EndUpdate();
        }
        FetchOwnIcons();

        LayoutColumns();
        // and once more after the control has settled, in case filling the list changed
        // its scrollbars - that happens without a resize event to react to
        if (IsHandleCreated) BeginInvoke(LayoutColumns);
        Invalidate();

        var index = Math.Max(0, fallbackIndex);
        if (selectName != null)
        {
            var found = _entries.FindIndex(e => string.Equals(e.DisplayName, selectName, StringComparison.OrdinalIgnoreCase));
            if (found >= 0) index = found;
        }
        SetCursor(index);
    }

    public void SetCursor(int index)
    {
        if (Items.Count == 0) return;
        index = Math.Max(0, Math.Min(index, Items.Count - 1));
        Items[index].Selected = true;
        Items[index].Focused = true;
        EnsureVisible(index);
    }

    /// <summary>Marked entries, or - when nothing is marked - the one under the cursor.</summary>
    public List<FsEntry> Target()
    {
        var marked = _entries.Where(e => e.Marked && !e.IsParent).ToList();
        if (marked.Count > 0) return marked;
        var cur = Current;
        return cur is { IsParent: false } ? new List<FsEntry> { cur } : new List<FsEntry>();
    }

    public void ClearMarks()
    {
        foreach (var e in _entries) e.Marked = false;
        Invalidate();
        MarksChanged?.Invoke();
    }

    /// <summary>Space landed on a folder - the panel works out how big it is.</summary>
    public event Action<FsEntry>? SizeRequested;

    private void ToggleMark(bool moveDown, bool measure = false)
    {
        var index = SelectedIndices.Count > 0 ? SelectedIndices[0] : -1;
        if (index < 0) return;

        if (!_entries[index].IsParent)
        {
            _entries[index].Marked = !_entries[index].Marked;
            Invalidate();
            MarksChanged?.Invoke();
            // Space on a folder also measures it, as in Total Commander
            if (measure && _entries[index].IsDir) SizeRequested?.Invoke(_entries[index]);
        }
        if (moveDown) SetCursor(index + 1);
    }

    /// <summary>Marks (or unmarks) every entry the predicate picks; the parent link never counts.</summary>
    public void Mark(Func<FsEntry, bool> which, bool marked)
    {
        foreach (var entry in _entries.Where(x => !x.IsParent && which(x))) entry.Marked = marked;
        Invalidate();
        MarksChanged?.Invoke();
    }

    public void InvertMarks()
    {
        foreach (var entry in _entries.Where(x => !x.IsParent)) entry.Marked = !entry.Marked;
        Invalidate();
        MarksChanged?.Invoke();
    }

    /// <summary>Which frame the "still counting" spinner is on; the panel's timer advances it.</summary>
    public int SpinnerFrame { get; set; }

    /// <summary>Repaints one row - after its size was computed, say.</summary>
    public void RefreshRow(FsEntry entry)
    {
        var index = _entries.IndexOf(entry);
        if (index < 0 || index >= Items.Count) return;
        Items[index].SubItems[2].Text = entry.SizeText;
        Invalidate(Items[index].Bounds);
    }

    // ---- rename in place ----------------------------------------------------------

    private bool _renaming;
    private FsEntry? _renamed;   // held by itself, not by row: a reload may reorder the rows meanwhile

    /// <summary>The edit box of Shift+F6 is open - its keys are its own.</summary>
    public bool Renaming => _renaming;

    /// <summary>Shift+F6: the name under the cursor turns into an edit box.</summary>
    public void BeginRename()
    {
        var index = SelectedIndices.Count > 0 ? SelectedIndices[0] : -1;
        if (index < 0 || _entries[index].IsParent) return;

        // the item shows the name without its extension; the editor has to offer the whole thing
        _renaming = true;
        _renamed = _entries[index];
        Items[index].Text = _entries[index].DisplayName;
        Items[index].BeginEdit();
    }

    protected override void OnBeforeLabelEdit(LabelEditEventArgs e)
    {
        // a slow double click or F2 must not open the editor - only BeginRename does
        e.CancelEdit = !_renaming;
        base.OnBeforeLabelEdit(e);
    }

    protected override void OnAfterLabelEdit(LabelEditEventArgs e)
    {
        base.OnAfterLabelEdit(e);
        _renaming = false;
        e.CancelEdit = true;   // the panel rereads itself; the item keeps its split name
        var entry = _renamed;
        _renamed = null;
        if (e.Item >= 0 && e.Item < _entries.Count) Items[e.Item].Text = _entries[e.Item].NamePart;
        if (entry == null) return;

        var name = e.Label?.Trim();
        if (string.IsNullOrEmpty(name) || string.Equals(name, entry.DisplayName, StringComparison.Ordinal)) return;
        RenameRequested?.Invoke(entry, name!);
    }

    // ---- keys -------------------------------------------------------------------------

    /// <summary>
    /// Typing goes to the command line, the way Total Commander does it, so "cd .." needs
    /// no click first. Alt with a letter is the quick search instead - the jump the list
    /// used to do on plain letters; it never gets here, though: an Alt character arrives
    /// as WM_SYSCHAR, which Control does not turn into KeyPress, so <see cref="WndProc"/>
    /// takes it. AltGr arrives as Ctrl+Alt and types what it types (\, @, { on a Czech
    /// keyboard) through a plain WM_CHAR, so it counts as typing, not as Alt.
    /// </summary>
    protected override void OnKeyPress(KeyPressEventArgs e)
    {
        var c = e.KeyChar;
        if (!char.IsControl(c))
        {
            if (c != ' ')   // Space marks - handled in OnKeyDown, a Shift+Space is not typing either
            {
                TypedToCommandLine?.Invoke(c);
                e.Handled = true;   // also keeps the list's own incremental search out of it
                return;
            }
        }
        base.OnKeyPress(e);
    }

    private string _search = string.Empty;
    private DateTime _searchAt;

    /// <summary>
    /// Alt+letters: jump to the next name starting with what was typed. Letters typed
    /// within a second build one prefix; a single letter pressed again moves on to the
    /// next match, so Alt+D Alt+D walks through everything starting with D.
    /// </summary>
    private void QuickSearch(char c)
    {
        if (_entries.Count == 0) return;
        var now = DateTime.UtcNow;
        if ((now - _searchAt).TotalMilliseconds > 1000) _search = string.Empty;
        _searchAt = now;
        // the same single letter again walks on to the next name instead of looking for "dd"
        if (_search.Length == 1 && char.ToUpperInvariant(_search[0]) == char.ToUpperInvariant(c)) _search = string.Empty;
        _search += c;

        var start = SelectedIndices.Count > 0 ? SelectedIndices[0] : 0;
        var from = _search.Length == 1 ? start + 1 : start;
        for (var k = 0; k < _entries.Count; k++)
        {
            var i = (from + k) % _entries.Count;
            var entry = _entries[i];
            if (!entry.IsParent && entry.DisplayName.StartsWith(_search, StringComparison.CurrentCultureIgnoreCase))
            {
                SetCursor(i);
                return;
            }
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        switch (e.KeyCode)
        {
            case Keys.Enter when e.Modifiers == Keys.None:
                ActivateRequested?.Invoke();
                e.Handled = e.SuppressKeyPress = true;
                return;
            case Keys.Space when e.Modifiers == Keys.None:
                ToggleMark(false, measure: true);
                e.Handled = e.SuppressKeyPress = true;
                return;
            case Keys.Insert:
                ToggleMark(true);
                e.Handled = e.SuppressKeyPress = true;
                return;
            case Keys.Multiply when e.Modifiers == Keys.None:   // numpad star inverts the marks
                InvertMarks();
                e.Handled = e.SuppressKeyPress = true;
                return;
            // Shift with the arrows marks on the way, the way a commander does it
            case Keys.Down when e.Modifiers == Keys.Shift:
                ToggleMark(true);
                e.Handled = e.SuppressKeyPress = true;
                return;
            case Keys.Up when e.Modifiers == Keys.Shift:
                ToggleMark(false);
                SetCursor((SelectedIndices.Count > 0 ? SelectedIndices[0] : 0) - 1);
                e.Handled = e.SuppressKeyPress = true;
                return;
            case Keys.A when e.Modifiers == Keys.Control:
                Mark(_ => true, true);
                e.Handled = e.SuppressKeyPress = true;
                return;
            case Keys.F10 when e.Modifiers == Keys.Shift:
            case Keys.Apps:
                var row = SelectedIndices.Count > 0 ? Items[SelectedIndices[0]].Bounds : new Rectangle(0, 0, 0, 0);
                MenuRequested?.Invoke(new Point(row.Left + LogicalToDeviceUnits(40), row.Bottom));
                e.Handled = e.SuppressKeyPress = true;
                return;
        }
        base.OnKeyDown(e);
    }

    // ---- mouse: right button, drag out, drop in ---------------------------------------

    private Point _pressed;
    private bool _mayDrag;

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        var hit = HitTest(e.Location).Item;

        if (e.Button == MouseButtons.Right)
        {
            // the menu acts on what is under the pointer, so the cursor goes there first
            if (hit != null) SetCursor(hit.Index);
            MenuRequested?.Invoke(e.Location);
            return;
        }

        _mayDrag = e.Button == MouseButtons.Left && hit != null && !_entries[hit.Index].IsParent;
        _pressed = e.Location;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _mayDrag = false;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_mayDrag || e.Button != MouseButtons.Left) return;

        var drag = SystemInformation.DragSize;
        if (Math.Abs(e.X - _pressed.X) < drag.Width / 2 && Math.Abs(e.Y - _pressed.Y) < drag.Height / 2) return;
        _mayDrag = false;

        var targets = Target();
        var paths = targets.Select(t => t.FullPath).ToArray();
        // a phone's items and the insides of a ZIP have no path Explorer could take - F5 copies them instead
        if (paths.Length == 0 || paths.Any(Portable.IsDevicePath) || targets.Any(t => t.InArchive)) return;

        // a plain file drop, so Explorer takes it as readily as the other panel does
        var data = new DataObject();
        var list = new System.Collections.Specialized.StringCollection();
        list.AddRange(paths);
        data.SetFileDropList(list);
        DoDragDrop(data, DragDropEffects.Copy | DragDropEffects.Move);
    }

    /// <summary>Ctrl means copy, Shift means move, nothing means copy - Explorer's rules for another disk.</summary>
    private static DragDropEffects EffectFor(DragEventArgs e)
    {
        var ctrl = (e.KeyState & 8) != 0;
        var shift = (e.KeyState & 4) != 0;
        if (shift && !ctrl && (e.AllowedEffect & DragDropEffects.Move) != 0) return DragDropEffects.Move;
        return (e.AllowedEffect & DragDropEffects.Copy) != 0 ? DragDropEffects.Copy : DragDropEffects.None;
    }

    protected override void OnDragEnter(DragEventArgs e)
    {
        base.OnDragEnter(e);
        e.Effect = e.Data?.GetDataPresent(DataFormats.FileDrop) == true ? EffectFor(e) : DragDropEffects.None;
    }

    protected override void OnDragOver(DragEventArgs e)
    {
        base.OnDragOver(e);
        e.Effect = e.Data?.GetDataPresent(DataFormats.FileDrop) == true ? EffectFor(e) : DragDropEffects.None;
    }

    protected override void OnDragDrop(DragEventArgs e)
    {
        base.OnDragDrop(e);
        if (e.Data?.GetData(DataFormats.FileDrop) is not string[] paths || paths.Length == 0) return;

        // dropped onto a folder row means into that folder; anywhere else means this directory
        var hit = HitTest(PointToClient(new Point(e.X, e.Y))).Item;
        string? into = null;
        if (hit != null && hit.Index < _entries.Count)
        {
            var entry = _entries[hit.Index];
            if (entry.IsDir && !entry.IsParent) into = entry.FullPath;
        }

        FilesDropped?.Invoke(paths, e.Effect == DragDropEffects.Move, into);
    }

    protected override void OnDoubleClick(EventArgs e)
    {
        base.OnDoubleClick(e);
        ActivateRequested?.Invoke();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        LayoutColumns();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        ApplyMetrics();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyScrollBarTheme();
    }

    /// <summary>
    /// The scrollbars are drawn by the system theme, which is light no matter what the
    /// list around them looks like. Windows 10 1809 and later carry a dark variant under
    /// the name DarkMode_Explorer; older systems do not know it and simply keep the light
    /// bars, which is the worst that can happen.
    /// </summary>
    private void ApplyScrollBarTheme()
    {
        if (!IsHandleCreated) return;
        // Only DarkMode_Explorer darkens a list's scrollbars (DarkMode_CFD and _ItemsView
        // leave them white). It also draws the column separators down through the empty
        // space under the last row - PaintEmptyArea covers that. Light mode gets the
        // default theme back, the one the list always had.
        SetWindowTheme(Handle, Theme.Mode == ThemeMode.Dark ? "DarkMode_Explorer" : null, null);
        Invalidate();
    }

    /// <summary>
    /// Width of a vertical scrollbar on the monitor the list is on now. DeviceDpi is no
    /// help here - on .NET Framework it stays at 96 while the bar is really 21 px wide at
    /// 125 %, so the window is asked for its own DPI.
    /// </summary>
    private int ScrollBarWidth
    {
        get
        {
            try
            {
                var dpi = IsHandleCreated ? GetDpiForWindow(Handle) : 0;
                return dpi > 0 ? GetSystemMetricsForDpi(SM_CXVSCROLL, dpi) : SystemInformation.VerticalScrollBarWidth;
            }
            catch (EntryPointNotFoundException)
            {
                return SystemInformation.VerticalScrollBarWidth;   // before Windows 10 1607
            }
        }
    }

    private bool NeedsVerticalScrollBar
    {
        get
        {
            if (Items.Count == 0) return false;
            var row = Items[0].Bounds;
            if (row.Height <= 0) return false;
            var header = Math.Max(0, row.Top);            // the first row starts under the header
            // The full height, not ClientSize: a horizontal bar that is up right now takes
            // its strip off the client area, and counting that would keep it up for good.
            return Items.Count * row.Height > Height - header;
        }
    }

    /// <summary>
    /// Keeps the horizontal scrollbar away while the columns fit. The list sizes its header
    /// to the whole window, the strip under the vertical bar included, and takes its
    /// scroll range from that - measured: columns 542, client 543, range 563. So the bar
    /// shows up by exactly its own width whenever the vertical one is there, whatever the
    /// columns do. Dropping WS_HSCROLL as the frame is worked out removes it; when the
    /// columns really are wider (a very narrow panel) the style stays and it scrolls.
    /// </summary>
    protected override void WndProc(ref Message m)
    {
        // The list puts the style back on its own without asking for a new frame, and the
        // vertical bar is then drawn short with a corner box under it - so the style also
        // goes right before the frame is painted.
        if ((m.Msg == WM_NCCALCSIZE || m.Msg == WM_NCPAINT) && IsHandleCreated)
        {
            var style = GetWindowLong(Handle, GWL_STYLE);
            if ((style & WS_HSCROLL) != 0 && ColumnsFit(style))
                SetWindowLong(Handle, GWL_STYLE, style & ~WS_HSCROLL);
        }

        // Alt+letter is the quick search. It comes as WM_SYSCHAR, which Control never
        // turns into KeyPress (WM_SYSCHAR is not in its WndProc); left alone it reaches
        // DefWindowProc, which looks for a menu mnemonic, finds none and beeps.
        if (m.Msg == WM_SYSCHAR)
        {
            var c = unchecked((char)(long)m.WParam);
            if (!char.IsControl(c) && (ModifierKeys & (Keys.Control | Keys.Alt)) == Keys.Alt)
            {
                QuickSearch(c);
                return;
            }
        }

        base.WndProc(ref m);
        if (m.Msg == WM_PAINT) PaintEmptyArea();
    }

    /// <summary>
    /// Fills the space under the last row with the list's own background. The dark
    /// Explorer theme draws the column separators through it, which no other theme with
    /// dark scrollbars avoids. The header is a child window and the list clips children,
    /// so starting at the top when the list is empty does not paint over it.
    /// </summary>
    private void PaintEmptyArea()
    {
        if (!IsHandleCreated || View != View.Details) return;
        var top = Items.Count > 0 ? Math.Max(0, Items[Items.Count - 1].Bounds.Bottom) : 0;
        var height = ClientSize.Height - top;
        if (height <= 0) return;
        using var g = CreateGraphics();
        using var brush = new SolidBrush(BackColor);
        g.FillRectangle(brush, 0, top, ClientSize.Width, height);
        if (_loadingText != null && Items.Count == 0) DrawLoading(g);
    }

    // ---- reading placeholder ----------------------------------------------------------

    private string? _loadingText;
    private int _loadingFrame;

    /// <summary>True while the rows are cleared and the "Reading..." placeholder is up.</summary>
    public bool IsLoading => _loadingText != null;

    /// <summary>
    /// Clears the rows of the folder being left and shows a turning arc with
    /// <paramref name="text"/> instead. On a slow share (Wi-Fi) the old rows stayed up for
    /// seconds under the new path and the panel looked as if nothing was happening.
    /// </summary>
    public void ShowLoading(string text)
    {
        ++_iconGeneration;   // icons still coming for the old rows are not wanted
        BeginUpdate();
        try
        {
            Items.Clear();
            _entries.Clear();
        }
        finally
        {
            EndUpdate();
        }
        _loadingText = text;
        Invalidate();
    }

    /// <summary>Moves the arc on - painted straight over the empty area, no full repaint, no flicker.</summary>
    public void AdvanceLoading()
    {
        if (_loadingText == null) return;
        _loadingFrame++;
        PaintEmptyArea();
    }

    public void HideLoading()
    {
        if (_loadingText == null) return;
        _loadingText = null;
        Invalidate();
    }

    private void DrawLoading(Graphics g)
    {
        var d = LogicalToDeviceUnits(16);
        var gap = LogicalToDeviceUnits(8);
        var margin = LogicalToDeviceUnits(12);
        var textHeight = TextRenderer.MeasureText("Xgy", Theme.UiFont).Height;
        var maxText = Math.Max(0, ClientSize.Width - 2 * margin - d - gap);
        var textWidth = Math.Min(maxText, TextRenderer.MeasureText(_loadingText, Theme.UiFont).Width);
        var left = Math.Max(margin, (ClientSize.Width - d - gap - textWidth) / 2);
        // below the header, a third of the way down - where the eye goes after a step into a folder
        var y = Math.Max(LogicalToDeviceUnits(48), ClientSize.Height / 3);

        var arc = new Rectangle(left, y + (textHeight - d) / 2, d, d);
        using (var pen = new Pen(Theme.Accent, Math.Max(1.5f, d / 7f)))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.DrawArc(pen, arc, _loadingFrame * 30 % 360, 270);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.Default;
        }
        var textRect = new Rectangle(left + d + gap, y, textWidth, textHeight);
        TextRenderer.DrawText(g, _loadingText, Theme.UiFont, textRect, Theme.SurfaceDim,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.PathEllipsis |
            TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
    }

    private bool ColumnsFit(int style)
    {
        var sum = 0;
        foreach (ColumnHeader c in Columns) sum += c.Width;
        var usable = Width - ((style & WS_VSCROLL) != 0 ? ScrollBarWidth : 0);
        return sum < usable;
    }

    private bool HasVerticalScrollBar =>
        IsHandleCreated && (GetWindowLong(Handle, GWL_STYLE) & WS_VSCROLL) != 0;

    private const int GWL_STYLE = -16;
    private const int WS_VSCROLL = 0x00200000;
    private const int WS_HSCROLL = 0x00100000;
    private const int WM_NCCALCSIZE = 0x0083;
    private const int WM_NCPAINT = 0x0085;
    private const int WM_PAINT = 0x000F;
    private const int WM_SYSCHAR = 0x0106;

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int value);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);
    private const int SM_CXVSCROLL = 2;

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr hwnd, string? appName, string? idList);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetricsForDpi(int index, uint dpi);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    private void LayoutColumns()
    {
        // The columns have to fill the usable width exactly. Too narrow and the header
        // paints the gap itself in the system colour - a white block in the dark theme.
        // Too wide and the list grows a horizontal scrollbar. Whether the vertical
        // scrollbar takes its 20-odd pixels is worked out here from the row count rather
        // than read back from the control, which only updates it a beat later - so the real
        // client width is corrected for a bar that is about to appear or go.
        var bar = ScrollBarWidth;
        var available = ClientSize.Width
                        + (HasVerticalScrollBar ? bar : 0)
                        - (NeedsVerticalScrollBar ? bar : 0);

        var fixedWidth = Columns[1].Width + Columns[2].Width + Columns[3].Width + Columns[4].Width;
        // One pixel short of the usable width on purpose: the list puts up a horizontal
        // scrollbar as soon as the columns reach it exactly, and a single pixel of unused
        // header is not something anybody can see.
        // The floor only matters in a narrow panel, where the alternative is a horizontal
        // scrollbar; 100 keeps the default window at 125 % free of one with room to spare.
        var name = Math.Max(LogicalToDeviceUnits(100), available - fixedWidth - 1);
        Columns[0].Width = name;
        Invalidate();   // a width change only repaints the newly exposed strip on its own
    }

    // ---- drawing ------------------------------------------------------------------

    protected override void OnDrawColumnHeader(DrawListViewColumnHeaderEventArgs e)
    {
        using var back = new SolidBrush(Theme.SurfaceAlt);
        e.Graphics.FillRectangle(back, e.Bounds);
        using var line = new Pen(Theme.SurfaceLine);
        e.Graphics.DrawLine(line, e.Bounds.Right - 1, e.Bounds.Top + 4, e.Bounds.Right - 1, e.Bounds.Bottom - 4);
        e.Graphics.DrawLine(line, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);

        var text = e.Header?.Text ?? string.Empty;
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis |
                    (e.Header?.TextAlign == HorizontalAlignment.Right
                        ? TextFormatFlags.Right
                        : TextFormatFlags.Left);
        var r = Rectangle.Inflate(e.Bounds, -6, 0);

        // the sorted column carries a small arrow in the accent colour
        if (e.ColumnIndex == SortColumn)
        {
            var arrow = _sortAscending ? "▲" : "▼";
            var w = TextRenderer.MeasureText(arrow, Theme.SmallFont).Width;
            // on the far side from the caption, so the two never touch
            var rightAligned = e.Header?.TextAlign == HorizontalAlignment.Right;
            var arrowRect = new Rectangle(rightAligned ? r.Left : r.Right - w, r.Top, w, r.Height);
            TextRenderer.DrawText(e.Graphics, arrow, Theme.SmallFont, arrowRect, Theme.Accent,
                TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            if (rightAligned) r.X += w + 2;
            r.Width -= w + 2;
        }

        TextRenderer.DrawText(e.Graphics, text, Theme.SmallFont, r, Theme.SurfaceDim, flags);
    }

    private int SortColumn => _sortKey switch
    {
        SortKey.Ext => 1,
        SortKey.Size => 2,
        SortKey.Date => 3,
        _ => 0
    };

    /// <summary>Tells the header which column is sorted and which way; it repaints itself.</summary>
    public void ShowSort(SortKey key, bool ascending)
    {
        _sortKey = key;
        _sortAscending = ascending;
        LayoutColumns();   // a width change is what makes the header repaint
    }

    /// <summary>
    /// The whole row is painted here, column by column. DrawSubItem is deliberately left
    /// empty: the control does not raise it for every row on every repaint, which leaves
    /// scattered rows without their size and date.
    /// </summary>
    protected override void OnDrawItem(DrawListViewItemEventArgs e)
    {
        var isCursor = e.Item != null && e.Item.Selected;
        var back = isCursor ? (PanelActive ? Theme.CursorFill : Theme.CursorIdle) : Theme.Surface;
        using (var brush = new SolidBrush(back))
            e.Graphics.FillRectangle(brush, e.Bounds);

        if (isCursor && PanelActive)
        {
            using var pen = new Pen(Theme.Accent);
            e.Graphics.DrawRectangle(pen, e.Bounds.X, e.Bounds.Y, e.Bounds.Width - 1, e.Bounds.Height - 1);
            // and a stripe on the left, the way Explorer marks the current row on Windows 11
            using var stripe = new SolidBrush(Theme.Accent);
            e.Graphics.FillRectangle(stripe, e.Bounds.X, e.Bounds.Y + 3, LogicalToDeviceUnits(3), e.Bounds.Height - 6);
        }

        if (e.Item == null || e.ItemIndex < 0 || e.ItemIndex >= _entries.Count) return;
        var entry = _entries[e.ItemIndex];

        var color = entry.Marked ? Theme.MarkText
                  : entry.IsDir ? Theme.DirText
                  : (entry.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0 ? Theme.SurfaceDim
                  : Theme.SurfaceText;
        var font = entry.IsDir ? Theme.UiBold : Theme.UiFont;

        var x = e.Bounds.X;
        for (var column = 0; column < Columns.Count; column++)
        {
            var cell = new Rectangle(x, e.Bounds.Y, Columns[column].Width, e.Bounds.Height);
            x += Columns[column].Width;

            if (column == 0)
            {
                var icon = e.Item.ImageIndex;
                if (icon >= 0 && icon < ShellIcons.Images.Images.Count)
                    ShellIcons.Images.Draw(e.Graphics, cell.X + 3, cell.Y + (cell.Height - 16) / 2, icon);
                cell = new Rectangle(cell.X + 22, cell.Y, cell.Width - 24, cell.Height);
            }
            else
            {
                cell = Rectangle.Inflate(cell, -4, 0);
            }

            if (column == 1 && entry.Sizing)
            {
                // A folder has no extension, so its Ext cell is free: a small arc turns at the
                // right edge of it, right next to the size that grows while the walk runs.
                // The Size column keeps its measured width, so the number is never clipped.
                var d = Math.Max(8, cell.Height - LogicalToDeviceUnits(8));
                var arc = new Rectangle(cell.Right - d, cell.Y + (cell.Height - d) / 2, d, d);
                using var pen = new Pen(Theme.Accent, Math.Max(1.5f, d / 6f));
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                e.Graphics.DrawArc(pen, arc, SpinnerFrame * 30 % 360, 270);
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.Default;
                continue;
            }

            if (column == 1 && entry.IsDir && entry.SizeIncomplete)
            {
                // same free Ext cell: the total next to it misses folders that could not be read
                TextRenderer.DrawText(e.Graphics, "!", Theme.UiBold, cell, Theme.Alarm,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
                continue;
            }

            var text = column < e.Item.SubItems.Count ? e.Item.SubItems[column].Text : string.Empty;
            if (text.Length == 0) continue;

            var align = Columns[column].TextAlign == HorizontalAlignment.Right
                ? TextFormatFlags.Right
                : TextFormatFlags.Left;
            // "no access" is a warning, not a size; dark red is unreadable on the blue cursor row
            var ink = column == 2 && entry.NoAccess && !isCursor && !entry.Marked ? Theme.Alarm : color;
            TextRenderer.DrawText(e.Graphics, text, font, cell, ink,
                align | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }

    protected override void OnDrawSubItem(DrawListViewSubItemEventArgs e)
    {
        // intentionally empty - OnDrawItem paints the complete row
    }
}
