using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace MHCommander;

/// <summary>
/// Ctrl+M - many names at once from a pattern, as the multi-rename tool in Total
/// Commander. The name and the extension each have a mask made of placeholders and
/// plain text; then an optional search and replace and a change of case. The new names
/// are worked out here, without touching the disk, so the dialog can show them as they
/// are typed; <see cref="Run"/> does the renaming.
/// </summary>
internal static class MultiRename
{
    internal sealed record Options(string NameMask, string ExtMask, string Search, string Replace,
                                   CaseChange Case, long CounterStart, long CounterStep, int CounterDigits);

    internal enum CaseChange { Unchanged, Lower, Upper, FirstUpper }

    /// <summary>One row of the preview: the item, its new name, and why it cannot have it (null = fine).</summary>
    internal sealed record Planned(FsEntry Entry, string NewName, string? Problem)
    {
        public bool Changes => Problem == null && !string.Equals(Entry.DisplayName, NewName, StringComparison.Ordinal);
    }

    private static readonly Regex Placeholder = new(@"\[([^\[\]]*)\]", RegexOptions.Compiled);

    /// <summary>
    /// The new names for <paramref name="items"/>. <paramref name="others"/> are the names
    /// in the folder that are not being renamed - a new name must not land on one of them.
    /// </summary>
    public static List<Planned> Plan(IReadOnlyList<FsEntry> items, Options o, IEnumerable<string> others)
    {
        var names = new List<string>(items.Count);
        for (var i = 0; i < items.Count; i++)
        {
            var e = items[i];
            var counter = o.CounterStart + i * o.CounterStep;
            var name = Expand(o.NameMask, e, counter, o.CounterDigits);
            var ext = Expand(o.ExtMask, e, counter, o.CounterDigits);
            var full = ext.Length > 0 ? name + "." + ext : name;
            if (o.Search.Length > 0)
                full = Regex.Replace(full, Regex.Escape(o.Search), o.Replace.Replace("$", "$$"), RegexOptions.IgnoreCase);
            full = o.Case switch
            {
                CaseChange.Lower => full.ToLower(CultureInfo.CurrentCulture),
                CaseChange.Upper => full.ToUpper(CultureInfo.CurrentCulture),
                CaseChange.FirstUpper => full.Length == 0 ? full
                    : char.ToUpper(full[0], CultureInfo.CurrentCulture) + full.Substring(1).ToLower(CultureInfo.CurrentCulture),
                _ => full
            };
            names.Add(full);
        }

        // Windows trims trailing dots and spaces itself - "a." would quietly become "a"
        var taken = new HashSet<string>(others, StringComparer.OrdinalIgnoreCase);
        var counts = names.GroupBy(n => n, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        var result = new List<Planned>(items.Count);
        for (var i = 0; i < items.Count; i++)
        {
            var n = names[i];
            string? problem = null;
            if (n.Trim().Length == 0) problem = "empty name";
            else if (n.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) problem = "a character a name cannot have";
            else if (n.EndsWith(".", StringComparison.Ordinal) || n.EndsWith(" ", StringComparison.Ordinal)) problem = "ends with a dot or space";
            else if (counts[n] > 1) problem = "the same new name twice";
            else if (taken.Contains(n)) problem = "already in the folder";
            result.Add(new Planned(items[i], n, problem));
        }
        return result;
    }

    /// <summary>
    /// Fills in the placeholders: [N] name, [N2-5] its letters 2 to 5, [N3] letter 3,
    /// [N2-] from letter 2 on; [E] the extension (with the same ranges); [C] the counter;
    /// [YMD] and [hms] the date and time of the file; [P] the folder it is in. Anything
    /// else in brackets stays as it is.
    /// </summary>
    private static string Expand(string mask, FsEntry e, long counter, int digits)
    {
        return Placeholder.Replace(mask, m =>
        {
            var token = m.Groups[1].Value;
            if (token.Length == 0) return m.Value;
            switch (token)
            {
                case "C": return counter.ToString(new string('0', Math.Max(1, digits)), CultureInfo.InvariantCulture);
                case "YMD": return e.Modified.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
                case "hms": return e.Modified.ToString("HHmmss", CultureInfo.InvariantCulture);
                case "Y": return e.Modified.ToString("yyyy", CultureInfo.InvariantCulture);
                case "M": return e.Modified.ToString("MM", CultureInfo.InvariantCulture);
                case "D": return e.Modified.ToString("dd", CultureInfo.InvariantCulture);
                case "P": return Path.GetFileName(Path.GetDirectoryName(e.FullPath) ?? string.Empty) ?? string.Empty;
            }
            var source = token[0] switch { 'N' => e.NamePart, 'E' => e.ExtPart, _ => (string?)null };
            if (source == null) return m.Value;
            return Range(source, token.Substring(1)) ?? m.Value;
        });
    }

    /// <summary>"" whole, "3" one letter, "2-5" a range, "2-" to the end; letters count from 1. Null for nonsense.</summary>
    private static string? Range(string s, string spec)
    {
        if (spec.Length == 0) return s;
        var dash = spec.IndexOf('-');
        if (dash < 0)
            return int.TryParse(spec, NumberStyles.None, CultureInfo.InvariantCulture, out var at)
                ? (at >= 1 && at <= s.Length ? s.Substring(at - 1, 1) : string.Empty) : null;
        if (!int.TryParse(spec.Substring(0, dash), NumberStyles.None, CultureInfo.InvariantCulture, out var from) || from < 1) return null;
        var to = s.Length;
        var tail = spec.Substring(dash + 1);
        if (tail.Length > 0 && !int.TryParse(tail, NumberStyles.None, CultureInfo.InvariantCulture, out to)) return null;
        to = Math.Min(to, s.Length);
        return from > to ? string.Empty : s.Substring(from - 1, to - from + 1);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MoveFileEx(string from, string to, uint flags);

    /// <summary>
    /// Renames on a worker thread. Names that swap places (a -> b while b -> a) go through
    /// a temporary name first, so neither hits the other. MoveFileEx without the replace
    /// flag never overwrites, and lets a change of case through. Stops at the first error
    /// and returns how many were renamed and what went wrong.
    /// </summary>
    public static (int Done, string? Error) Run(string folder, List<Planned> plan)
    {
        var moves = plan.Where(p => p.Changes).ToList();
        var oldNames = new HashSet<string>(moves.Select(p => p.Entry.DisplayName), StringComparer.OrdinalIgnoreCase);

        // Asked of the disk before anything moves: the dialog checked against the rows of
        // the panel, and a hidden file is not among them. Found only halfway through, the
        // clash stopped the run with half the names changed.
        foreach (var p in moves)
        {
            if (oldNames.Contains(p.NewName)) continue;   // a name of this very batch - it will be free by then
            var target = Path.Combine(folder, p.NewName);
            if (LongPath.FileExists(target) || LongPath.DirectoryExists(target))
                return (0, $"{p.NewName} is already in the folder (a hidden file?) - nothing was renamed");
        }

        var staged = new List<(Planned Item, string From)>();
        var done = 0;

        // whatever still sits under a temporary name goes back to its own
        void Unpark(IEnumerable<(Planned Item, string From)> left)
        {
            foreach (var (item, from) in left)
                if (from != item.Entry.FullPath)
                    MoveFileEx(LongPath.Prefix(from), LongPath.Prefix(item.Entry.FullPath), 0);
        }

        foreach (var p in moves)
        {
            // landing on a name another item still holds (case aside) - park it first
            var clash = oldNames.Contains(p.NewName) && !string.Equals(p.NewName, p.Entry.DisplayName, StringComparison.OrdinalIgnoreCase);
            if (!clash) { staged.Add((p, p.Entry.FullPath)); continue; }
            var parked = Path.Combine(folder, p.Entry.DisplayName + ".mhc-rename-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            if (!MoveFileEx(LongPath.Prefix(p.Entry.FullPath), LongPath.Prefix(parked), 0))
            {
                var error = Marshal.GetLastWin32Error().AsMessage();
                Unpark(staged);
                return (done, $"{p.Entry.DisplayName}: {error}");
            }
            staged.Add((p, parked));
        }

        // the direct ones first, so the names the parked ones want are free by then
        var ordered = staged.OrderBy(s => s.From == s.Item.Entry.FullPath ? 0 : 1).ToList();
        for (var i = 0; i < ordered.Count; i++)
        {
            var (p, from) = ordered[i];
            var to = Path.Combine(folder, p.NewName);
            if (!MoveFileEx(LongPath.Prefix(from), LongPath.Prefix(to), 0))
            {
                var error = Marshal.GetLastWin32Error().AsMessage();
                // this one and every parked one after it: back to their own names, not left
                // behind as name.mhc-rename-xxxxxxxx
                Unpark(ordered.Skip(i));
                return (done, $"{p.Entry.DisplayName} -> {p.NewName}: {error}");
            }
            done++;
        }
        return (done, null);
    }
}

/// <summary>The Ctrl+M dialog: the masks on top, the preview of old and new names below.</summary>
internal sealed class MultiRenameForm : ThemedForm
{
    private readonly IReadOnlyList<FsEntry> _items;
    private readonly HashSet<string> _others;
    private readonly TextBox _nameMask = NewBox("[N]");
    private readonly TextBox _extMask = NewBox("[E]");
    private readonly TextBox _search = NewBox(string.Empty);
    private readonly TextBox _replace = NewBox(string.Empty);
    private readonly ComboBox _case = new();
    private readonly TextBox _start = NewBox("1");
    private readonly TextBox _step = NewBox("1");
    private readonly TextBox _digits = NewBox("1");
    private readonly ListView _preview = new BufferedListView();
    private readonly Label _status = new();
    private readonly ThemeButton _rename = new() { Text = "Rename" };
    private readonly ThemeButton _cancel = new() { Text = "Cancel", DialogResult = DialogResult.Cancel };

    private List<MultiRename.Planned> _plan = new();

    /// <summary>What the dialog was left with when Rename was pressed.</summary>
    public List<MultiRename.Planned> Plan => _plan;

    private sealed class BufferedListView : ListView
    {
        public BufferedListView() { DoubleBuffered = true; }
    }

    public MultiRenameForm(IReadOnlyList<FsEntry> items, IEnumerable<string> folderNames)
    {
        _items = items;
        var renamed = new HashSet<string>(items.Select(i => i.DisplayName), StringComparer.OrdinalIgnoreCase);
        _others = new HashSet<string>(folderNames.Where(n => !renamed.Contains(n)), StringComparer.OrdinalIgnoreCase);

        Text = "Multi-rename";
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        ShowInTaskbar = false;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(760, 560);
        MinimumSize = new Size(560, 420);
        BackColor = Theme.Plane;
        Font = Theme.UiFont;
        AppIcon.Apply(this);

        _case.DropDownStyle = ComboBoxStyle.DropDownList;
        Chrome.ThemeCombo(_case);
        _case.BackColor = Theme.ButtonFace;
        _case.ForeColor = Theme.Ink;
        _case.Items.AddRange(new object[] { "Unchanged", "lower case", "UPPER CASE", "First letter upper" });
        _case.SelectedIndex = 0;
        _case.Width = 150;
        foreach (var box in new[] { _start, _step, _digits }) box.Width = 50;

        var form = new TableLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2, Padding = new Padding(14, 12, 14, 4)
        };
        form.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        form.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        AddRow(form, "Name:", Filled(_nameMask));
        AddRow(form, "Extension:", Filled(_extMask));
        AddRow(form, string.Empty, Hint("[N] name   [N2-5] letters 2 to 5   [E] extension   [C] counter   [YMD] date   [hms] time   [P] folder"));
        AddRow(form, "Search for:", Filled(_search));
        AddRow(form, "Replace with:", Filled(_replace));
        AddRow(form, "Case:", Flow(_case, Caption("Counter from"), _start, Caption("step"), _step, Caption("digits"), _digits));

        BuildPreview();

        _status.Dock = DockStyle.Bottom;
        _status.AutoSize = false;
        _status.Height = Theme.SmallFont.Height + 10;
        _status.Font = Theme.SmallFont;
        _status.TextAlign = ContentAlignment.MiddleLeft;
        _status.Padding = new Padding(14, 0, 14, 0);
        _status.AutoEllipsis = true;

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(8, 4, 8, 8)
        };
        _cancel.Margin = _rename.Margin = new Padding(6, 0, 0, 0);
        buttons.Controls.AddRange(new Control[] { _cancel, _rename });
        _rename.Click += (_, _) => { if (_plan.Any(p => p.Changes) && _plan.All(p => p.Problem == null)) { DialogResult = DialogResult.OK; Close(); } };

        var list = new Panel { Dock = DockStyle.Fill, Padding = new Padding(14, 6, 14, 6), BackColor = Theme.Plane };
        var frame = new Panel { Dock = DockStyle.Fill, Padding = new Padding(1), BackColor = Theme.SurfaceLine };
        frame.Controls.Add(_preview);
        list.Controls.Add(frame);

        Controls.Add(list);
        Controls.Add(form);
        Controls.Add(_status);
        Controls.Add(buttons);
        AcceptButton = _rename;
        CancelButton = _cancel;

        foreach (var box in new[] { _nameMask, _extMask, _search, _replace, _start, _step, _digits })
            box.TextChanged += (_, _) => Recalculate();
        _case.SelectedIndexChanged += (_, _) => Recalculate();
        Recalculate();
    }

    private static TextBox NewBox(string text) => new()
    {
        Text = text, BorderStyle = BorderStyle.FixedSingle, BackColor = Theme.ButtonFace,
        ForeColor = Theme.Ink, Font = Theme.UiFont
    };

    private static Label Caption(string text) => new()
    {
        Text = text, AutoSize = true, ForeColor = Theme.Ink, Margin = new Padding(12, 5, 6, 0)
    };

    private static Label Hint(string text) => new()
    {
        Text = text, AutoSize = true, ForeColor = Theme.Muted, Font = Theme.SmallFont, Margin = new Padding(0, 2, 0, 4)
    };

    private static Control Filled(Control c) { c.Dock = DockStyle.Fill; return c; }

    private static Control Flow(params Control[] items)
    {
        var flow = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0) };
        foreach (var c in items) { if (c is TextBox or ComboBox) c.Margin = new Padding(0); flow.Controls.Add(c); }
        return flow;
    }

    private static void AddRow(TableLayoutPanel grid, string caption, Control content)
    {
        var row = grid.RowCount++;
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var label = new Label { Text = caption, AutoSize = true, ForeColor = Theme.Muted, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 10, 0) };
        if (content is not Label) { content.Margin = new Padding(0, 3, 0, 3); content.Anchor = AnchorStyles.Left | AnchorStyles.Right; }
        grid.Controls.Add(label, 0, row);
        grid.Controls.Add(content, 1, row);
    }

    private void BuildPreview()
    {
        _preview.Dock = DockStyle.Fill;
        _preview.View = View.Details;
        _preview.FullRowSelect = true;
        _preview.OwnerDraw = true;
        _preview.VirtualMode = true;
        _preview.RetrieveVirtualItem += (_, e) => e.Item = new ListViewItem(new[] { string.Empty, string.Empty });
        _preview.BorderStyle = BorderStyle.None;
        _preview.HeaderStyle = ColumnHeaderStyle.Nonclickable;
        _preview.BackColor = Theme.Surface;
        _preview.ForeColor = Theme.SurfaceText;
        _preview.Font = Theme.UiFont;
        _preview.Columns.Add("Old name", 300);
        _preview.Columns.Add("New name", 300);
        _preview.DrawColumnHeader += OnDrawHeader;
        _preview.DrawItem += OnDrawRow;
        _preview.DrawSubItem += (_, _) => { };
        _preview.ClientSizeChanged += (_, _) => LayoutColumns();
    }

    private void LayoutColumns()
    {
        if (!_preview.IsHandleCreated || _preview.IsDisposed) return;
        var scrolls = false;
        if (_preview.VirtualListSize > 0)
        {
            var row = _preview.GetItemRect(0);
            scrolls = row.Height > 0 && _preview.VirtualListSize * row.Height > _preview.ClientSize.Height - Math.Max(0, row.Top);
        }
        var usable = _preview.Width - (scrolls ? SystemInformation.VerticalScrollBarWidth : 0) - 1;
        _preview.Columns[0].Width = usable / 2;
        _preview.Columns[1].Width = -2;   // the rest, never past the client width
        _preview.Invalidate();
    }

    private void OnDrawHeader(object? sender, DrawListViewColumnHeaderEventArgs e)
    {
        using var back = new SolidBrush(Theme.SurfaceAlt);
        e.Graphics.FillRectangle(back, e.Bounds);
        using var line = new Pen(Theme.SurfaceLine);
        e.Graphics.DrawLine(line, e.Bounds.Right - 1, e.Bounds.Top + 4, e.Bounds.Right - 1, e.Bounds.Bottom - 4);
        e.Graphics.DrawLine(line, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
        TextRenderer.DrawText(e.Graphics, e.Header?.Text ?? string.Empty, Theme.SmallFont,
            Rectangle.Inflate(e.Bounds, -6, 0), Theme.SurfaceDim, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
    }

    private void OnDrawRow(object? sender, DrawListViewItemEventArgs e)
    {
        using (var brush = new SolidBrush(Theme.Surface)) e.Graphics.FillRectangle(brush, e.Bounds);
        if (e.ItemIndex < 0 || e.ItemIndex >= _plan.Count) return;
        var p = _plan[e.ItemIndex];
        var font = p.Entry.IsDir ? Theme.UiBold : Theme.UiFont;
        var w0 = _preview.Columns[0].Width;
        var left = Rectangle.Inflate(new Rectangle(e.Bounds.X, e.Bounds.Y, w0, e.Bounds.Height), -6, 0);
        var right = Rectangle.Inflate(new Rectangle(e.Bounds.X + w0, e.Bounds.Y, e.Bounds.Width - w0, e.Bounds.Height), -6, 0);
        const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
        TextRenderer.DrawText(e.Graphics, p.Entry.DisplayName, font, left, Theme.SurfaceDim, flags);
        var (text, color) = p.Problem != null ? ($"{p.NewName}   ({p.Problem})", Theme.Alarm)
                          : p.Changes ? (p.NewName, Theme.SurfaceText)
                          : (p.NewName, Theme.SurfaceDim);
        TextRenderer.DrawText(e.Graphics, text, font, right, color, flags);
    }

    private void Recalculate()
    {
        if (!long.TryParse(_start.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var start)) start = 1;
        if (!long.TryParse(_step.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var step)) step = 1;
        if (!int.TryParse(_digits.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var digits)) digits = 1;
        digits = Math.Max(1, Math.Min(10, digits));

        var options = new MultiRename.Options(_nameMask.Text, _extMask.Text, _search.Text, _replace.Text,
            (MultiRename.CaseChange)Math.Max(0, _case.SelectedIndex), start, step, digits);
        _plan = MultiRename.Plan(_items, options, _others);
        _preview.VirtualListSize = _plan.Count;
        LayoutColumns();

        var bad = _plan.Count(p => p.Problem != null);
        var changing = _plan.Count(p => p.Changes);
        _rename.Enabled = bad == 0 && changing > 0;
        _status.ForeColor = bad > 0 ? Theme.Alarm : Theme.Muted;
        _status.Text = bad > 0 ? $"{bad} of the new names cannot be used - the red ones say why."
                     : changing == 0 ? "No name changes yet."
                     : $"{changing} of {_plan.Count} will be renamed. Enter renames, Esc cancels.";
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        LayoutColumns();
        _nameMask.Focus();
        _nameMask.SelectAll();
    }
}
