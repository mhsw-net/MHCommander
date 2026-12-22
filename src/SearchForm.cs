using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MHCommander;

/// <summary>
/// Alt+F7 - find files the way Total Commander does: a name mask, a folder to start in,
/// and when needed a size range and a date range. The walk runs on a worker thread and
/// the hits land in the list as they turn up, so a slow share shows progress rather than
/// a frozen window. Enter or a double click on a hit puts the panel's cursor on it.
/// </summary>
internal sealed class SearchForm : ThemedForm
{
    private readonly TextBox _mask = NewBox();
    private readonly TextBox _where = NewBox();
    private readonly CheckBox _subfolders = new ThemeCheck();
    private readonly TextBox _sizeFrom = NewBox();
    private readonly TextBox _sizeTo = NewBox();
    private readonly ComboBox _sizeUnit = new();
    private readonly TextBox _dateFrom = NewBox();
    private readonly TextBox _dateTo = NewBox();
    private readonly TextBox _text = NewBox();
    private readonly CheckBox _matchCase = new ThemeCheck();
    private readonly ListView _results = new BufferedListView();
    private readonly Label _status = new();
    private readonly Button _start = NewButton("Start search");
    private readonly Button _stop = NewButton("Stop");
    private readonly Button _goto = NewButton("Go to file");
    private readonly Button _close = NewButton("Close");

    private readonly List<Hit> _hits = new();
    private CancellationTokenSource? _cts;
    private int _generation;

    /// <summary>
    /// Hits the worker has found and the window has not shown yet. The worker appends
    /// under the lock; the pump timer moves them into <see cref="_hits"/> ten times a
    /// second, so the list is repainted at that rate no matter how fast a local disk
    /// delivers - *.* on a system drive is hundreds of thousands of hits.
    /// </summary>
    private readonly List<Hit> _incoming = new();
    private readonly object _incomingLock = new();
    private volatile string _walking = string.Empty;
    private readonly System.Windows.Forms.Timer _pump = new() { Interval = 100 };
    private bool _closing;
    private bool _laidOutScrolls;
    private int _laidOutWidth = -1;

    /// <summary>The entry the user chose with "Go to file"; null when the window was just closed.</summary>
    public string? Picked { get; private set; }

    /// <summary>The mask and start folder survive between openings, as they do in Total Commander.</summary>
    private static string _lastMask = "*.*";
    private static string _lastText = string.Empty;
    private static bool _lastMatchCase;

    /// <summary>
    /// A ListView paints its rows on a bare system-coloured background first, which in
    /// the dark theme is a white flash on every batch of hits; DoubleBuffered is protected,
    /// so a subclass is the way to turn it on.
    /// </summary>
    private sealed class BufferedListView : ListView
    {
        public BufferedListView() { DoubleBuffered = true; }

        /// <summary>
        /// The same cure as in FileList: the list takes its horizontal range from a header
        /// as wide as the whole window, so the horizontal bar comes up by the width of the
        /// vertical one whenever that is there. While the columns fit, the style goes as the
        /// frame is worked out and again before it is painted.
        /// </summary>
        protected override void WndProc(ref Message m)
        {
            if ((m.Msg == 0x0083 /* WM_NCCALCSIZE */ || m.Msg == 0x0085 /* WM_NCPAINT */) && IsHandleCreated)
            {
                var style = GetWindowLong(Handle, -16 /* GWL_STYLE */);
                if ((style & 0x00100000 /* WS_HSCROLL */) != 0)
                {
                    var sum = 0;
                    foreach (ColumnHeader c in Columns) sum += c.Width;
                    var usable = Width - ((style & 0x00200000 /* WS_VSCROLL */) != 0 ? Chrome.ScrollBarWidth(this) : 0);
                    if (sum <= usable) SetWindowLong(Handle, -16, style & ~0x00100000);
                }
            }
            base.WndProc(ref m);
        }

        /// <summary>
        /// The header is a window of its own and paints the strip past the last column
        /// itself - white, in dark mode, right above the vertical scrollbar. Its dark theme
        /// (Windows 10 1809+) paints that strip dark.
        /// </summary>
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            var header = SendMessage(Handle, 0x101F /* LVM_GETHEADER */, IntPtr.Zero, IntPtr.Zero);
            if (header != IntPtr.Zero)
                SetWindowTheme(header, Theme.Mode == ThemeMode.Dark ? "DarkMode_ItemsView" : null, null);
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr w, IntPtr l);

        [System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hwnd, string? appName, string? idList);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hwnd, int index);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hwnd, int index, int value);
    }

    private sealed record Hit(string Name, string Folder, string FullPath, bool IsDir, long Size, DateTime Modified);

    /// <summary>What the worker walks with - read from the boxes once, on the UI thread.</summary>
    private sealed record Criteria(Regex Mask, string Root, bool Subfolders,
                                   long? SizeMin, long? SizeMax, DateTime? DateMin, DateTime? DateMax,
                                   string? Text, bool MatchCase);

    private static readonly (string Label, long Factor)[] Units =
    {
        ("B", 1), ("kB", 1024), ("MB", 1024L * 1024), ("GB", 1024L * 1024 * 1024)
    };

    public SearchForm(string startFolder)
    {
        Text = "Find files";
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        ShowInTaskbar = false;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(780, 600);
        MinimumSize = new Size(560, 400);
        BackColor = Theme.Plane;
        Font = Theme.UiFont;
        KeyPreview = true;
        AppIcon.Apply(this);

        _mask.Text = _lastMask;
        _where.Text = startFolder;
        _where.AutoCompleteMode = AutoCompleteMode.Suggest;
        _where.AutoCompleteSource = AutoCompleteSource.FileSystemDirectories;

        _subfolders.Text = "Search subfolders";
        _subfolders.Checked = true;
        _subfolders.AutoSize = true;
        _subfolders.FlatStyle = FlatStyle.Flat;
        _subfolders.ForeColor = Theme.Ink;
        _subfolders.BackColor = Theme.Plane;

        _text.Text = _lastText;
        _matchCase.Text = "Match case";
        _matchCase.Checked = _lastMatchCase;
        _matchCase.AutoSize = true;
        _matchCase.FlatStyle = FlatStyle.Flat;
        _matchCase.ForeColor = Theme.Ink;
        _matchCase.BackColor = Theme.Plane;

        _sizeUnit.DropDownStyle = ComboBoxStyle.DropDownList;
        Chrome.ThemeCombo(_sizeUnit);   // the flat combo keeps a light edge in dark mode
        _sizeUnit.BackColor = Theme.ButtonFace;
        _sizeUnit.ForeColor = Theme.Ink;
        _sizeUnit.Width = 64;
        foreach (var (label, _) in Units) _sizeUnit.Items.Add(label);
        _sizeUnit.SelectedIndex = 1;   // kB, the unit Total Commander starts with

        foreach (var box in new[] { _sizeFrom, _sizeTo }) box.Width = 90;
        foreach (var box in new[] { _dateFrom, _dateTo }) box.Width = 110;

        var form = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            Padding = new Padding(14, 12, 14, 4)
        };
        form.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        form.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        AddRow(form, "Search for:", Filled(_mask));
        AddRow(form, "Search in:", Filled(_where));
        AddRow(form, string.Empty, _subfolders);
        AddRow(form, "Containing text:", Filled(_text));
        AddRow(form, string.Empty, Flow(_matchCase, Hint("UTF-8, UTF-16 and ANSI text; empty = any content")));
        AddRow(form, "Size:", Flow(_sizeFrom, Caption("to"), _sizeTo, _sizeUnit, Hint("leave a box empty for no limit")));
        AddRow(form, "Date:", Flow(_dateFrom, Caption("to"), _dateTo, Hint("yyyy-mm-dd, both ends included")));

        BuildResults();

        _status.Dock = DockStyle.Bottom;
        _status.AutoSize = false;
        _status.Height = Theme.SmallFont.Height + 10;
        _status.Font = Theme.SmallFont;
        _status.ForeColor = Theme.Muted;
        _status.TextAlign = ContentAlignment.MiddleLeft;
        _status.Padding = new Padding(14, 0, 14, 0);
        _status.AutoEllipsis = true;

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(8, 4, 8, 8)
        };
        buttons.Controls.AddRange(new Control[] { _close, _goto, _stop, _start });

        _start.Click += (_, _) => Start();
        _stop.Click += (_, _) => Stop();
        _goto.Click += (_, _) => GoToCurrent();
        _close.Click += (_, _) => Close();
        _stop.Enabled = false;
        _goto.Enabled = false;

        var list = new Panel { Dock = DockStyle.Fill, Padding = new Padding(14, 6, 14, 6), BackColor = Theme.Plane };
        var frame = new Panel { Dock = DockStyle.Fill, Padding = new Padding(1), BackColor = Theme.SurfaceLine };
        frame.Controls.Add(_results);
        list.Controls.Add(frame);

        Controls.Add(list);
        Controls.Add(form);
        Controls.Add(_status);
        Controls.Add(buttons);
        AcceptButton = _start;

        Say("Enter starts the search. Several masks go with a space: *.jpg *.png", false);
    }

    // ---- layout helpers ------------------------------------------------------------------

    private static TextBox NewBox() => new()
    {
        BorderStyle = BorderStyle.FixedSingle,
        BackColor = Theme.ButtonFace,
        ForeColor = Theme.Ink,
        Font = Theme.UiFont
    };

    private static Button NewButton(string text)
    {
        var b = new ThemeButton
        {
            Text = text,
            AutoSize = true,
            FlatStyle = FlatStyle.Flat,
            BackColor = Theme.ButtonFace,
            ForeColor = Theme.Ink,
            Padding = new Padding(10, 2, 10, 2),
            Margin = new Padding(6, 0, 0, 0)
        };
        b.FlatAppearance.BorderColor = Theme.ButtonEdge;
        return b;
    }

    private static Label Caption(string text) => new()
    {
        Text = text, AutoSize = true, ForeColor = Theme.Ink,
        Margin = new Padding(6, 5, 6, 0)
    };

    private static Label Hint(string text) => new()
    {
        Text = text, AutoSize = true, ForeColor = Theme.Muted, Font = Theme.SmallFont,
        Margin = new Padding(10, 6, 0, 0)
    };

    private static Control Filled(Control c) { c.Dock = DockStyle.Fill; return c; }

    private static Control Flow(params Control[] items)
    {
        var flow = new FlowLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false, Margin = new Padding(0)
        };
        foreach (var c in items) { if (c is TextBox or ComboBox) c.Margin = new Padding(0, 0, 0, 0); flow.Controls.Add(c); }
        return flow;
    }

    private static void AddRow(TableLayoutPanel grid, string caption, Control content)
    {
        var row = grid.RowCount++;
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var label = new Label
        {
            Text = caption, AutoSize = true, ForeColor = Theme.Muted,
            Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 10, 0)
        };
        content.Margin = new Padding(0, 3, 0, 3);
        if (content is not Label) content.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        grid.Controls.Add(label, 0, row);
        grid.Controls.Add(content, 1, row);
    }

    // ---- the result list -----------------------------------------------------------------

    private void BuildResults()
    {
        _results.Dock = DockStyle.Fill;
        Chrome.ThemeScrollBars(_results);   // the system's own are light in dark mode
        _results.View = View.Details;
        _results.FullRowSelect = true;
        _results.MultiSelect = false;
        _results.HideSelection = false;
        _results.OwnerDraw = true;
        // Virtual: the control keeps no items of its own, only a count, and asks for a
        // row when it paints one. Adding a real ListViewItem per hit is what froze the
        // window once the hits ran into six figures.
        _results.VirtualMode = true;
        // the item has to carry a sub-item per column or the control throws; the texts
        // themselves do not matter, OnDrawRow paints straight from _hits
        _results.RetrieveVirtualItem += (_, e) =>
            e.Item = new ListViewItem(new[]
            {
                e.ItemIndex < _hits.Count ? _hits[e.ItemIndex].Name : string.Empty,
                string.Empty, string.Empty, string.Empty
            });
        _results.BorderStyle = BorderStyle.None;
        _results.HeaderStyle = ColumnHeaderStyle.Nonclickable;
        _results.BackColor = Theme.Surface;
        _results.ForeColor = Theme.SurfaceText;
        _results.Font = Theme.UiFont;
        _results.Columns.Add("Name", 220, HorizontalAlignment.Left);
        _results.Columns.Add("Folder", 300, HorizontalAlignment.Left);
        _results.Columns.Add("Size", 100, HorizontalAlignment.Right);
        _results.Columns.Add("Date", 130, HorizontalAlignment.Left);
        _results.DrawColumnHeader += OnDrawHeader;
        _results.DrawItem += OnDrawRow;
        _results.DrawSubItem += (_, _) => { };
        _results.ClientSizeChanged += (_, _) => LayoutColumns();
        _results.DoubleClick += (_, _) => GoToCurrent();
        _results.SelectedIndexChanged += (_, _) => _goto.Enabled = _results.SelectedIndices.Count > 0;
        _results.VirtualItemsSelectionRangeChanged += (_, _) => _goto.Enabled = _results.SelectedIndices.Count > 0;
        _pump.Tick += (_, _) => Pump();
    }

    /// <summary>
    /// Fits the columns to the list, one pixel short so no horizontal scrollbar turns up.
    /// Whether the vertical scrollbar is there is worked out from the row count, the way
    /// FileList does it - the control only reports it a beat later, and the header would
    /// paint the leftover strip in the system colour.
    /// </summary>
    private void LayoutColumns()
    {
        // While the window is going away the list still reports its items but can no
        // longer measure them - Items[0].Bounds throws - and the size change that the
        // handle teardown raises must not reach it.
        if (_closing || !_results.IsHandleCreated || _results.Disposing || _results.IsDisposed) return;
        var pad = LogicalToDeviceUnits(14);
        int Measure(string s) => TextRenderer.MeasureText(s, Theme.UiBold).Width;
        _results.Columns[2].Width = Measure("999 999 999") + pad;
        _results.Columns[3].Width = Measure("2026-09-10 16:08") + pad;

        var scrolls = false;
        if (_results.VirtualListSize > 0)
        {
            var row = _results.GetItemRect(0);
            scrolls = row.Height > 0 && _results.VirtualListSize * row.Height > _results.ClientSize.Height - Math.Max(0, row.Top);
        }
        // only when something changed - every width set repaints the header, and during
        // a search this is called for each batch of hits
        var width = _results.Width;
        if (scrolls == _laidOutScrolls && width == _laidOutWidth) return;
        _laidOutScrolls = scrolls;
        _laidOutWidth = width;

        var usable = width - (scrolls ? Chrome.ScrollBarWidth(_results) : 0);
        var rest = usable - _results.Columns[2].Width - _results.Columns[3].Width - 1;
        var name = Math.Max(LogicalToDeviceUnits(120), rest * 2 / 5);
        _results.Columns[0].Width = name;
        _results.Columns[1].Width = Math.Max(LogicalToDeviceUnits(120), rest - name);
        // Fixed widths that add up to one pixel under the usable width, as in FileList. The
        // "fill the rest" width (-2) stretched the last column under the vertical scrollbar.
        _results.Invalidate();
    }

    private void OnDrawHeader(object? sender, DrawListViewColumnHeaderEventArgs e)
    {
        using var back = new SolidBrush(Theme.SurfaceAlt);
        e.Graphics.FillRectangle(back, e.Bounds);
        using var line = new Pen(Theme.SurfaceLine);
        e.Graphics.DrawLine(line, e.Bounds.Right - 1, e.Bounds.Top + 4, e.Bounds.Right - 1, e.Bounds.Bottom - 4);
        e.Graphics.DrawLine(line, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis |
                    (e.Header?.TextAlign == HorizontalAlignment.Right ? TextFormatFlags.Right : TextFormatFlags.Left);
        TextRenderer.DrawText(e.Graphics, e.Header?.Text ?? string.Empty, Theme.SmallFont,
            Rectangle.Inflate(e.Bounds, -6, 0), Theme.SurfaceDim, flags);
    }

    private void OnDrawRow(object? sender, DrawListViewItemEventArgs e)
    {
        // in virtual mode e.State flags every row as selected once the list has scrolled;
        // the selection itself is one index and the control answers that reliably
        var selected = _results.SelectedIndices.Count > 0 && _results.SelectedIndices[0] == e.ItemIndex;
        using (var brush = new SolidBrush(selected ? (_results.Focused ? Theme.CursorFill : Theme.CursorIdle) : Theme.Surface))
            e.Graphics.FillRectangle(brush, e.Bounds);
        if (selected && _results.Focused)
        {
            using var pen = new Pen(Theme.Accent);
            e.Graphics.DrawRectangle(pen, e.Bounds.X, e.Bounds.Y, e.Bounds.Width - 1, e.Bounds.Height - 1);
        }
        if (e.ItemIndex < 0 || e.ItemIndex >= _hits.Count) return;

        var hit = _hits[e.ItemIndex];
        var font = hit.IsDir ? Theme.UiBold : Theme.UiFont;
        var x = e.Bounds.X;
        for (var column = 0; column < _results.Columns.Count; column++)
        {
            var cell = Rectangle.Inflate(new Rectangle(x, e.Bounds.Y, _results.Columns[column].Width, e.Bounds.Height), -6, 0);
            x += _results.Columns[column].Width;
            var (text, color, align) = column switch
            {
                0 => (hit.Name, hit.IsDir ? Theme.DirText : Theme.SurfaceText, TextFormatFlags.Left),
                1 => (hit.Folder, Theme.SurfaceDim, TextFormatFlags.Left | TextFormatFlags.PathEllipsis),
                2 => (hit.IsDir ? "<DIR>" : hit.Size.ToString("N0", CultureInfo.CurrentCulture), Theme.SurfaceText, TextFormatFlags.Right),
                _ => (hit.Modified.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), Theme.SurfaceText, TextFormatFlags.Left)
            };
            if ((align & TextFormatFlags.PathEllipsis) == 0) align |= TextFormatFlags.EndEllipsis;
            TextRenderer.DrawText(e.Graphics, text, font, cell, color, align | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }

    // ---- running the search --------------------------------------------------------------

    private bool Searching => _cts != null;

    private void Start()
    {
        if (Searching) return;
        if (!TryReadCriteria(out var criteria)) return;
        _lastMask = _mask.Text.Trim();
        _lastText = _text.Text;
        _lastMatchCase = _matchCase.Checked;

        _hits.Clear();
        lock (_incomingLock) _incoming.Clear();
        _results.VirtualListSize = 0;
        _results.Invalidate();
        _goto.Enabled = false;
        _start.Enabled = false;
        _stop.Enabled = true;

        var generation = ++_generation;
        var cts = new CancellationTokenSource();
        _cts = cts;
        var token = cts.Token;

        _walking = criteria!.Root;
        _pump.Start();

        Task.Run(() =>
        {
            try
            {
                Walk(criteria, token,
                    batch => { lock (_incomingLock) _incoming.AddRange(batch); },
                    folder => _walking = folder);
            }
            catch (OperationCanceledException) { }
            catch (Exception)
            {
                // an odd name the framework chokes on, say - what was found stays; without
                // this the task died quietly and the window stayed "searching" for good
            }
            // not disposed: Stop, Esc and Go to file may still reach for it on the UI thread
            Post(() => { if (generation == _generation) Finished(token.IsCancellationRequested); });
        });
    }

    private const FileAttributes CloudOnly = FileAttributes.Offline | (FileAttributes)0x00400000 | (FileAttributes)0x00040000;   // RECALL_ON_DATA_ACCESS, RECALL_ON_OPEN

    private void Post(Action action)
    {
        if (IsDisposed || !IsHandleCreated) return;
        try { BeginInvoke(action); }
        catch (InvalidOperationException) { }   // the window went away under the worker
    }

    private void Stop()
    {
        _cts?.Cancel();
    }

    private void Finished(bool cancelled)
    {
        _pump.Stop();
        Pump();   // whatever arrived since the last tick
        _cts = null;
        _start.Enabled = true;
        _stop.Enabled = false;
        var what = _hits.Count == 1 ? "1 item" : $"{_hits.Count} items";
        Say(cancelled ? $"Stopped - {what} found so far." : $"Done - {what} found.", false);
        if (_hits.Count > 0 && _results.SelectedIndices.Count == 0)
        {
            _results.SelectedIndices.Add(0);
            _results.Focus();
        }
    }

    /// <summary>One tick: takes what the worker has piled up, grows the list, refreshes the status line.</summary>
    private void Pump()
    {
        if (_closing) return;
        List<Hit>? fresh = null;
        lock (_incomingLock)
        {
            if (_incoming.Count > 0) { fresh = new List<Hit>(_incoming); _incoming.Clear(); }
        }
        if (fresh != null)
        {
            _hits.AddRange(fresh);
            _results.VirtualListSize = _hits.Count;
            LayoutColumns();   // the vertical scrollbar may just have appeared
        }
        if (Searching) Say($"Searching {_walking} - {_hits.Count} found", false);
    }

    private void Say(string text, bool isError)
    {
        _status.Text = text;
        _status.ForeColor = isError ? Theme.Alarm : Theme.Muted;
    }

    /// <summary>Reads the boxes; a box that cannot be read gets the focus and the reason goes to the status line.</summary>
    private bool TryReadCriteria(out Criteria? criteria)
    {
        criteria = null;
        var root = _where.Text.Trim().Trim('"');
        if (root.Length == 0 || !LongPath.DirectoryExists(root))
        {
            Say("The folder to search in does not exist.", true);
            _where.Focus();
            return false;
        }
        var factor = Units[Math.Max(0, _sizeUnit.SelectedIndex)].Factor;
        if (!TrySize(_sizeFrom, factor, out var sizeMin) || !TrySize(_sizeTo, factor, out var sizeMax)) return false;
        if (!TryDate(_dateFrom, out var dateMin) || !TryDate(_dateTo, out var dateMax)) return false;
        if (sizeMin != null && sizeMax != null && sizeMin > sizeMax) { Say("The size range is upside down.", true); _sizeFrom.Focus(); return false; }
        if (dateMin != null && dateMax != null && dateMin > dateMax) { Say("The date range is upside down.", true); _dateFrom.Focus(); return false; }

        var mask = _mask.Text.Trim();
        if (mask.Length == 0) mask = "*";
        // the text is taken as typed - a leading or trailing space can be what is looked for
        var text = _text.Text.Length > 0 ? _text.Text : null;
        criteria = new Criteria(Wildcard.ToRegex(mask), root, _subfolders.Checked,
                                sizeMin, sizeMax, dateMin,
                                // "to" day included; the last day there is has no day after it
                                dateMax >= DateTime.MaxValue.Date ? null : dateMax?.AddDays(1),
                                text, _matchCase.Checked);
        return true;
    }

    private bool TrySize(TextBox box, long factor, out long? bytes)
    {
        bytes = null;
        var text = box.Text.Trim();
        if (text.Length == 0) return true;
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var d)
            || double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out d))
        {
            if (d >= 0) { bytes = (long)Math.Round(d * factor); return true; }
        }
        Say("The size has to be a number.", true);
        box.Focus();
        return false;
    }

    private bool TryDate(TextBox box, out DateTime? date)
    {
        date = null;
        var text = box.Text.Trim();
        if (text.Length == 0) return true;
        if (DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            || DateTime.TryParse(text, CultureInfo.CurrentCulture, DateTimeStyles.None, out d))
        {
            date = d.Date;
            return true;
        }
        Say("The date has to look like 2026-09-15.", true);
        box.Focus();
        return false;
    }

    /// <summary>
    /// The walk itself, on the worker. Hits go out in batches so the list is not asked
    /// to repaint for every file; the folder being read goes out a few times a second.
    /// A folder that cannot be entered is skipped, and so is a junction - it could loop.
    /// </summary>
    private static void Walk(Criteria c, CancellationToken token, Action<List<Hit>> report, Action<string> progress)
    {
        var pending = new Stack<string>();
        pending.Push(c.Root);
        var batch = new List<Hit>();
        var lastFlush = Environment.TickCount;
        var lastProgress = 0;

        void Flush()
        {
            if (batch.Count == 0) return;
            report(batch);
            batch = new List<Hit>();
            lastFlush = Environment.TickCount;
        }

        while (pending.Count > 0)
        {
            token.ThrowIfCancellationRequested();
            var folder = pending.Pop();
            if (Environment.TickCount - lastProgress > 250) { progress(folder); lastProgress = Environment.TickCount; }

            IEnumerable<FileSystemInfo> children;
            try { children = new DirectoryInfo(LongPath.Prefix(folder)).EnumerateFileSystemInfos(); }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException) { continue; }

            var subfolders = new List<string>();
            try
            {
                foreach (var child in children)
                {
                    token.ThrowIfCancellationRequested();
                    var isDir = (child.Attributes & FileAttributes.Directory) != 0;
                    // paths are built from the plain folder - FullName of a prefixed listing carries \\?\
                    var full = Path.Combine(folder, child.Name);
                    if (isDir && c.Subfolders && !LongPath.IsLink(full, child.Attributes))
                        subfolders.Add(full);

                    if (!c.Mask.IsMatch(child.Name)) continue;
                    var size = isDir ? 0 : (child as FileInfo)?.Length ?? 0;
                    if (isDir && (c.SizeMin != null || c.SizeMax != null)) continue;   // a folder has no size to compare
                    if (c.SizeMin != null && size < c.SizeMin) continue;
                    if (c.SizeMax != null && size > c.SizeMax) continue;
                    var when = child.LastWriteTime;
                    if (c.DateMin != null && when < c.DateMin) continue;
                    if (c.DateMax != null && when >= c.DateMax) continue;
                    if (c.Text != null)
                    {
                        if (isDir) continue;   // only files have content
                        // a file that lives only in the cloud (OneDrive) would be downloaded
                        // to be read - a text search must not pull a whole account down
                        if ((child.Attributes & CloudOnly) != 0) continue;
                        // the name passed - the content is read now, which takes a while; the
                        // status line says which file, not just which folder
                        if (Environment.TickCount - lastProgress > 250) { progress(full); lastProgress = Environment.TickCount; }
                        if (!FileContains(full, c.Text, c.MatchCase, token)) continue;
                    }

                    batch.Add(new Hit(child.Name, folder, full, isDir, size, when));
                    if (batch.Count >= 100 || Environment.TickCount - lastFlush > 50) Flush();
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
            {
                // the listing broke half way - what was read is kept, the rest is skipped
            }

            // pushed in reverse so the walk comes out in the order the listing gave
            for (var i = subfolders.Count - 1; i >= 0; i--) pending.Push(subfolders[i]);
        }
        Flush();
    }

    /// <summary>
    /// Whether the file holds <paramref name="text"/>. Read in 1 MB chunks with an overlap,
    /// so a hit across a chunk border is not missed. A file with a UTF-16 BOM (or the zeros
    /// of UTF-16 without one) is decoded as UTF-16; anything else as UTF-8 and, when the
    /// text has letters outside ASCII, also as the system ANSI page - an old Czech text
    /// file is Windows-1250, and "žluťoučký" is different bytes there. Binary files are
    /// searched too, the way Total Commander does it: the ASCII strings in an exe are found.
    /// </summary>
    private static bool FileContains(string path, string text, bool matchCase, CancellationToken token)
    {
        var comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var ascii = text.All(ch => ch < 128);
        const int Chunk = 1 << 20;
        // room for the longest spelling of the text: four bytes a character in UTF-8, kept even for UTF-16
        var overlap = (text.Length * 4 + 4) & ~1;

        try
        {
            using var stream = new FileStream(LongPath.Prefix(path), FileMode.Open, FileAccess.Read,
                                              FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan);
            var buffer = new byte[Chunk + overlap];
            var carried = 0;
            var first = true;
            var utf16 = false;
            int read;
            while ((read = stream.Read(buffer, carried, Chunk)) > 0)
            {
                token.ThrowIfCancellationRequested();
                var count = carried + read;
                var start = 0;
                if (first)
                {
                    first = false;
                    if (count >= 2 && buffer[0] == 0xFF && buffer[1] == 0xFE) { utf16 = true; start = 2; }
                    else utf16 = LooksUtf16(buffer, count);
                    if (count >= 3 && buffer[0] == 0xEF && buffer[1] == 0xBB && buffer[2] == 0xBF) start = 3;
                }

                if (utf16)
                {
                    if (Encoding.Unicode.GetString(buffer, start, (count - start) & ~1).IndexOf(text, comparison) >= 0) return true;
                }
                else
                {
                    if (Encoding.UTF8.GetString(buffer, start, count - start).IndexOf(text, comparison) >= 0) return true;
                    if (!ascii && Encoding.Default.GetString(buffer, start, count - start).IndexOf(text, comparison) >= 0) return true;
                }

                // the tail goes to the front of the next chunk; even length keeps UTF-16 aligned
                carried = Math.Min(overlap, count - start) & ~1;
                Buffer.BlockCopy(buffer, count - carried, buffer, 0, carried);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // a locked or unreadable file is simply not a hit
        }
        return false;
    }

    /// <summary>UTF-16 LE without a BOM: plain text has a zero in nearly every odd byte (as in ViewerForm).</summary>
    private static bool LooksUtf16(byte[] data, int count)
    {
        var limit = Math.Min(count, 4096) & ~1;
        if (limit < 8) return false;
        int zerosOdd = 0, zerosEven = 0;
        for (var i = 0; i < limit; i += 2)
        {
            if (data[i] == 0) zerosEven++;
            if (data[i + 1] == 0) zerosOdd++;
        }
        var pairs = limit / 2;
        return zerosOdd > pairs * 3 / 10 && zerosEven < pairs / 20;
    }

    // ---- leaving --------------------------------------------------------------------------

    private void GoToCurrent()
    {
        if (_results.SelectedIndices.Count == 0) return;
        var index = _results.SelectedIndices[0];
        if (index < 0 || index >= _hits.Count) return;
        Picked = _hits[index].FullPath;
        _cts?.Cancel();
        DialogResult = DialogResult.OK;
        Close();
    }

    protected override bool ProcessDialogKey(Keys keyData)
    {
        if (keyData == Keys.Enter && _results.Focused) { GoToCurrent(); return true; }
        if (keyData == Keys.Escape)
        {
            // Esc stops a running search first; a second Esc closes the window
            if (Searching) { Stop(); return true; }
            Close();
            return true;
        }
        return base.ProcessDialogKey(keyData);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        LayoutColumns();
        _mask.Focus();
        _mask.SelectAll();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _closing = true;
        _pump.Stop();
        _generation++;   // anything still on its way from the worker is dropped
        _cts?.Cancel();
        base.OnFormClosing(e);
    }
}
