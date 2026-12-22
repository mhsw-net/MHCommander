using System.Globalization;
using System.Runtime.InteropServices;

namespace MHCommander;

/// <summary>
/// One half of the window: drive selector, path bar, file list and the info line
/// underneath. Directory reads run on a worker thread, the result comes back through
/// BeginInvoke - a slow network share must not freeze the UI.
/// </summary>
internal sealed class FilePanel : UserControl
{
    private readonly ComboBox _drives = new();
    private readonly Label _free = new();
    private readonly Label _path = new();
    private readonly TextBox _pathEdit = new();
    private readonly Label _info = new();
    private readonly TextBox _filterEdit = new();
    private readonly FileList _list = new();

    /// <summary>Everything the last read produced - the list shows what the filter lets through.</summary>
    private List<FsEntry> _all = new();
    private string _filter = string.Empty;
    private readonly Panel _driveHost = new();
    private readonly Panel _pathHost = new();
    private readonly Panel _infoHost = new();
    private readonly TableLayoutPanel _root = new();

    private string _current = string.Empty;

    /// <summary>The folder whose rows are on screen. Differs from _current while a read is on its way.</summary>
    private string _arrived = string.Empty;
    private bool _active;
    private bool _fillingDrives;
    private int _generation;

    /// <summary>Root the drive box was last built for - it is only rebuilt when it changes.</summary>
    private string _drivesRoot = string.Empty;

    private SortKey _sortKey = SortKey.Name;
    private bool _sortAscending = true;

    public event Action<FilePanel>? GotActive;
    public event Action<FsEntry>? FileActivated;
    public event Action<string, bool>? Status;   // message, isError

    /// <summary>The panel shows a different folder now - the command line prompt follows it.</summary>
    public event Action<FilePanel>? PathChanged;

    /// <summary>Files dropped onto this panel: paths, move or copy, the target folder.</summary>
    public event Action<FilePanel, string[], bool, string>? FilesDropped;

    /// <summary>Right click or Shift+F10 - the window owns the menu, the panel only says where.</summary>
    public event Action<FilePanel, Point>? MenuRequested;

    public FilePanel()
    {
        BackColor = Theme.Surface;
        Margin = new Padding(0);

        var root = _root;
        root.Dock = DockStyle.Fill;
        root.ColumnCount = 1;
        root.RowCount = 4;
        root.BackColor = Theme.Surface;

        // Placeholders only - ApplyMetrics measures the real heights once the panel knows
        // which display it is on. A fixed pixel row clips its text on a scaled screen.
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));    // drive bar
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));    // path bar
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));    // list
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));    // info line

        root.Controls.Add(BuildDriveBar(), 0, 0);
        root.Controls.Add(BuildPathBar(), 0, 1);
        root.Controls.Add(_list, 0, 2);
        root.Controls.Add(BuildInfoBar(), 0, 3);
        Controls.Add(root);

        _list.Dock = DockStyle.Fill;
        _list.ActivateRequested += Activate;
        _list.MarksChanged += UpdateInfo;
        _list.SelectedIndexChanged += (_, _) => UpdateInfo();
        _list.GotFocus += (_, _) => GotActive?.Invoke(this);
        _list.ColumnClick += OnColumnClick;
        _list.RenameRequested += Rename;
        _list.SizeRequested += ComputeSize;
        _sizeTimer.Tick += OnSizeTick;
        _loadTimer.Tick += OnLoadTick;
        _list.FilesDropped += (paths, move, into) => FilesDropped?.Invoke(this, paths, move, into ?? _current);
        _list.MenuRequested += at => MenuRequested?.Invoke(this, _list.PointToScreen(at));
    }

    /// <summary>True while either the path bar or the filter is a text box - keys go to it then.</summary>
    public bool Editing => PathEditing || _filterEdit.Visible || _list.Renaming;

    public string CurrentPath => _current;

    /// <summary>Screen point just under the path bar - where Ctrl+D opens its menu.</summary>
    public Point MenuAnchor => _path.PointToScreen(new Point(0, _path.Height));

    public FileList List => _list;

    public bool Active
    {
        get => _active;
        set
        {
            _active = value;
            _list.PanelActive = value;
            _path.BackColor = value ? Theme.Accent : Theme.SurfaceAlt;
            _path.ForeColor = value ? Color.White : Theme.SurfaceDim;
            // a 1 px frame round the panel, in the accent when it is the active one
            Padding = new Padding(1);
            BackColor = value ? Theme.Accent : Theme.SurfaceLine;
            _list.Invalidate();
        }
    }

    public void FocusList() => _list.Focus();

    /// <summary>
    /// Sizes every fixed row from the text it has to hold. Called on start-up and again
    /// whenever the panel lands on a display with a different scaling.
    /// </summary>
    public void ApplyMetrics()
    {
        var line = TextRenderer.MeasureText("Xgy", _path.Font).Height;
        var small = TextRenderer.MeasureText("Xgy", _info.Font).Height;
        var combo = Math.Max(_drives.PreferredHeight, line + LogicalToDeviceUnits(8));

        _root.RowStyles[0].Height = combo + LogicalToDeviceUnits(6);    // drive bar
        _root.RowStyles[1].Height = line + LogicalToDeviceUnits(10);    // path bar
        // the info line doubles as the filter box, which needs a little more room
        _root.RowStyles[3].Height = Math.Max(small + LogicalToDeviceUnits(12),
                                             _filterEdit.PreferredHeight + LogicalToDeviceUnits(6));

        _drives.Width = LogicalToDeviceUnits(170);
        _list.ApplyMetrics();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        ApplyMetrics();
    }

    /// <summary>Recolours every part of the panel after a theme switch.</summary>
    public void ApplyTheme()
    {
        Chrome.ApplyCombo(_drives);
        BackColor = Theme.Surface;
        foreach (var host in new Control[] { _root, _driveHost, _pathHost, _infoHost })
            host.BackColor = Theme.Surface;

        _drives.BackColor = Theme.SurfaceAlt;
        _drives.ForeColor = Theme.SurfaceText;
        _free.ForeColor = Theme.SurfaceDim;
        _pathEdit.BackColor = Theme.Surface;
        _pathEdit.ForeColor = Theme.SurfaceText;
        _filterEdit.BackColor = Theme.Surface;
        _filterEdit.ForeColor = Theme.SurfaceText;
        _info.BackColor = Theme.SurfaceAlt;
        _info.ForeColor = _filter.Length > 0 ? Theme.Accent : Theme.SurfaceDim;
        _list.ApplyTheme();

        Active = _active;   // repaints the path bar in the right role colours
    }

    // ---- layout ---------------------------------------------------------------------

    private Control BuildDriveBar()
    {
        var bar = _driveHost;
        bar.Dock = DockStyle.Fill;
        bar.BackColor = Theme.Surface;
        bar.Padding = new Padding(4, 3, 4, 1);

        _drives.DropDownStyle = ComboBoxStyle.DropDownList;
        Chrome.ThemeCombo(_drives);   // drawn by the system theme - the flat one keeps a light edge
        _drives.BackColor = Theme.SurfaceAlt;
        _drives.ForeColor = Theme.SurfaceText;
        _drives.Font = Theme.UiFont;
        _drives.Dock = DockStyle.Left;
        _drives.Width = 170;
        _drives.IntegralHeight = false;
        _drives.SelectedIndexChanged += OnDriveChanged;
        // a drive mapped or unplugged elsewhere shows up the moment the list is opened
        _drives.DropDown += (_, _) => FillDrives(force: true);

        _free.Dock = DockStyle.Fill;
        _free.TextAlign = ContentAlignment.MiddleRight;
        _free.ForeColor = Theme.SurfaceDim;
        _free.Font = Theme.SmallFont;

        bar.Controls.Add(_free);
        bar.Controls.Add(_drives);
        return bar;
    }

    private Control BuildPathBar()
    {
        _path.Dock = DockStyle.Fill;
        _path.TextAlign = ContentAlignment.MiddleLeft;
        _path.BackColor = Theme.SurfaceAlt;
        _path.ForeColor = Theme.SurfaceDim;
        _path.Font = Theme.UiBold;
        _path.Padding = new Padding(8, 0, 8, 0);
        _path.AutoEllipsis = true;
        _path.Cursor = Cursors.IBeam;
        _path.Click += (_, _) => BeginEditPath();
        // nothing else says the bar is clickable - this is the only way in for a UNC path
        new ToolTip().SetToolTip(_path, @"Click to type a path (Ctrl+P) - a folder, %TEMP% or \\server\share");

        // Typed straight over the path bar. This is the only way in for a UNC path -
        // no drive letter stands for \\server\share, so it cannot come from the drive box.
        _pathEdit.Dock = DockStyle.Fill;
        _pathEdit.BorderStyle = BorderStyle.FixedSingle;
        _pathEdit.Font = Theme.UiBold;
        _pathEdit.BackColor = Theme.Surface;
        _pathEdit.ForeColor = Theme.SurfaceText;
        _pathEdit.AutoCompleteMode = AutoCompleteMode.Suggest;
        _pathEdit.AutoCompleteSource = AutoCompleteSource.FileSystemDirectories;
        _pathEdit.Visible = false;
        _pathEdit.KeyDown += OnPathEditKey;
        _pathEdit.LostFocus += (_, _) => EndEditPath(false);

        var host = _pathHost;
        host.Dock = DockStyle.Fill;
        host.BackColor = Theme.Surface;
        host.Padding = new Padding(4, 0, 4, 2);
        host.Controls.Add(_pathEdit);
        host.Controls.Add(_path);
        return host;
    }

    /// <summary>True while the path bar is a text box - the window lets keys through then.</summary>
    public bool PathEditing => _pathEdit.Visible;

    /// <summary>
    /// Turns the path bar into an input line (click on it, or Ctrl+P). Anything Windows
    /// understands goes in: a local path, %TEMP%, or \\server\share.
    /// </summary>
    public void BeginEditPath()
    {
        GotActive?.Invoke(this);
        if (_pathEdit.Visible) { _pathEdit.Focus(); return; }

        _pathEdit.Text = _current;
        _path.Visible = false;
        _pathEdit.Visible = true;
        _pathEdit.Focus();
        _pathEdit.SelectAll();
        Status?.Invoke(@"Type a path - a folder, %TEMP% or \\server\share. Enter opens it, Esc cancels.", false);
    }

    private void EndEditPath(bool go)
    {
        if (!_pathEdit.Visible) return;

        var typed = _pathEdit.Text.Trim().Trim('"');
        _pathEdit.Visible = false;
        _path.Visible = true;

        if (!go || typed.Length == 0) { FocusList(); return; }

        try
        {
            typed = Environment.ExpandEnvironmentVariables(typed);
        }
        catch (ArgumentException)
        {
            // an unbalanced % is not fatal - try the text as it was typed
        }

        Navigate(typed);
        FocusList();
    }

    private void OnPathEditKey(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Enter) { e.Handled = e.SuppressKeyPress = true; EndEditPath(true); }
        else if (e.KeyCode == Keys.Escape) { e.Handled = e.SuppressKeyPress = true; EndEditPath(false); }
    }

    private Control BuildInfoBar()
    {
        _info.Dock = DockStyle.Fill;
        _info.TextAlign = ContentAlignment.MiddleLeft;
        _info.BackColor = Theme.SurfaceAlt;
        _info.ForeColor = Theme.SurfaceDim;
        _info.Font = Theme.SmallFont;
        _info.Padding = new Padding(8, 0, 8, 0);

        // Ctrl+S turns the info line into the filter box, the same trick the path bar plays
        _filterEdit.Dock = DockStyle.Fill;
        _filterEdit.BorderStyle = BorderStyle.FixedSingle;
        _filterEdit.Font = Theme.UiFont;
        _filterEdit.BackColor = Theme.Surface;
        _filterEdit.ForeColor = Theme.SurfaceText;
        _filterEdit.Visible = false;
        _filterEdit.TextChanged += (_, _) => { if (_filterEdit.Visible) SetFilter(_filterEdit.Text); };
        _filterEdit.KeyDown += OnFilterEditKey;
        _filterEdit.LostFocus += (_, _) => EndFilter(keep: true);

        var host = _infoHost;
        host.Dock = DockStyle.Fill;
        host.BackColor = Theme.Surface;
        host.Padding = new Padding(4, 2, 4, 4);
        host.Controls.Add(_filterEdit);
        host.Controls.Add(_info);   // 26 px row - 22 clips the descenders
        return host;
    }

    // ---- filter ---------------------------------------------------------------------

    /// <summary>Ctrl+S: type a mask, the list narrows as you go. Esc clears it, Enter keeps it.</summary>
    public void BeginFilter()
    {
        GotActive?.Invoke(this);
        if (_filterEdit.Visible) { _filterEdit.Focus(); return; }

        _filterEdit.Text = _filter;
        _info.Visible = false;
        _filterEdit.Visible = true;
        _filterEdit.Focus();
        _filterEdit.SelectAll();
        Status?.Invoke("Filter: *.cs, report*, or just part of a name - several masks with a space. Enter keeps it, Esc clears it.", false);
    }

    private void EndFilter(bool keep)
    {
        if (!_filterEdit.Visible) return;
        _filterEdit.Visible = false;
        _info.Visible = true;
        if (!keep) SetFilter(string.Empty);
        UpdateInfo();
    }

    private void OnFilterEditKey(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Enter) { e.Handled = e.SuppressKeyPress = true; EndFilter(keep: true); FocusList(); }
        else if (e.KeyCode == Keys.Escape) { e.Handled = e.SuppressKeyPress = true; EndFilter(keep: false); FocusList(); }
    }

    /// <summary>Esc in the list clears a standing filter. True when there was one.</summary>
    public bool ClearFilter()
    {
        if (_filter.Length == 0) return false;
        SetFilter(string.Empty);
        return true;
    }

    private void SetFilter(string mask)
    {
        mask = mask.Trim();
        if (string.Equals(mask, _filter, StringComparison.Ordinal)) return;
        _filter = mask;
        _info.ForeColor = _filter.Length > 0 ? Theme.Accent : Theme.SurfaceDim;
        ShowEntries(_list.Current?.DisplayName, 0);
    }

    /// <summary>
    /// Hands the list what the filter lets through. Folders always stay - the filter is
    /// for finding files, not for hiding the way out.
    /// </summary>
    private void ShowEntries(string? selectName, int fallbackIndex)
    {
        IEnumerable<FsEntry> shown = _all;
        if (_filter.Length > 0)
        {
            var mask = Wildcard.ToRegex(_filter);
            shown = _all.Where(e => e.IsDir || mask.IsMatch(e.DisplayName));
        }
        _list.SetEntries(shown, selectName, fallbackIndex);
        UpdateInfo();
    }

    // ---- navigation -----------------------------------------------------------------

    // ---- history -----------------------------------------------------------------------

    /// <summary>A folder the panel was in, with the name the cursor stood on when it left.</summary>
    private sealed record Visit(string Path, string? Cursor);

    private enum HistoryMove { None, Back, Forward }

    private readonly Stack<Visit> _back = new();
    private readonly Stack<Visit> _forward = new();
    private readonly List<string> _recent = new();
    private const int RecentLength = 20;

    /// <summary>The folders this panel was in last, newest first - Alt+Down, and kept in the ini.</summary>
    public IReadOnlyList<string> Recent => _recent;

    /// <summary>The list from the ini, before the first read.</summary>
    public void SetRecent(IEnumerable<string> folders)
    {
        _recent.Clear();
        foreach (var f in folders)
            if (f.Length > 0 && !_recent.Contains(f, StringComparer.OrdinalIgnoreCase) && _recent.Count < RecentLength)
                _recent.Add(f);
    }

    private void RememberRecent(string folder)
    {
        _recent.RemoveAll(f => string.Equals(f, folder, StringComparison.OrdinalIgnoreCase));
        _recent.Insert(0, folder);
        if (_recent.Count > RecentLength) _recent.RemoveRange(RecentLength, _recent.Count - RecentLength);
    }

    public bool CanGoBack => _back.Count > 0;
    public bool CanGoForward => _forward.Count > 0;

    /// <summary>Alt+Left - the folder before, with the cursor where it was.</summary>
    public void GoBack()
    {
        if (_back.Count == 0) { Status?.Invoke("No folder to go back to.", false); return; }
        var visit = _back.Peek();
        NavigateTo(visit.Path, visit.Cursor, move: HistoryMove.Back);
    }

    /// <summary>Alt+Right - forward again, after going back.</summary>
    public void GoForward()
    {
        if (_forward.Count == 0) { Status?.Invoke("No folder to go forward to.", false); return; }
        var visit = _forward.Peek();
        NavigateTo(visit.Path, visit.Cursor, move: HistoryMove.Forward);
    }

    /// <summary>Reads <paramref name="path"/> and puts the cursor on <paramref name="selectName"/> if it is there.</summary>
    public void Navigate(string path, string? selectName = null, int fallbackIndex = 0, bool quiet = false)
        => NavigateTo(path, selectName, fallbackIndex, quiet, HistoryMove.None);

    /// <summary>
    /// A typed path made whole against this panel, not against the folder the program was
    /// started in (which is what GetFullPath would use): <c>sub</c> and <c>..</c> from
    /// here, <c>\tmp</c> on this panel's drive or share.
    /// </summary>
    public string Resolve(string path)
    {
        if (_current.Length == 0 || NetPath.IsUnc(path) || Portable.IsDevicePath(path) ||
            (path.Length >= 2 && path[1] == ':')) return path;
        if (NetPath.TryGetServerRoot(_current, out _)) return path;   // \\server has no folder to be relative to
        if (path.StartsWith("\\", StringComparison.Ordinal) || path.StartsWith("/", StringComparison.Ordinal))
            return Path.Combine(NetPath.RootOf(_current), path.TrimStart('\\', '/'));
        return Path.Combine(_current, path);
    }

    private void NavigateTo(string path, string? selectName, int fallbackIndex = 0, bool quiet = false,
                          HistoryMove move = HistoryMove.None)
    {
        string full;
        var resolved = Resolve(path);
        if (NetPath.TryGetServerRoot(path, out var server))
        {
            // \\server on its own is not a directory - the shares it offers are the
            // listing, and the framework path helpers throw on it, so it stops here.
            full = NetPath.ServerRoot(server);
        }
        else if (Portable.IsDevicePath(resolved))
        {
            // a phone or camera: not a path Windows knows, GetFullPath would throw on it
            full = Portable.Normalize(resolved);
        }
        else
        {
            try
            {
                // without the trailing backslash: C:\Windows\ would be its own parent
                full = LongPath.Clean(Path.GetFullPath(resolved));
            }
            catch (Exception ex)
            {
                Status?.Invoke($"Bad path: {ex.Message}", true);
                return;
            }

        }

        // Directory.Exists is one round trip of its own - on a slow share that is the
        // freeze before anything is even read, so the worker does it, not this thread.
        // "Where the panel was" is the folder whose rows are on screen (_arrived), not
        // _current: that is already the target of a read still on its way. Taken from
        // _current, a second step before the first one landed carried marks into another
        // folder, jammed the history and could leave B's path over A's rows.
        var previous = _arrived;
        var samePlace = string.Equals(previous, full, StringComparison.OrdinalIgnoreCase);
        var pathChanged = !string.Equals(_current, full, StringComparison.OrdinalIgnoreCase);
        var previousInfo = _info.Text;
        var leavingCursor = _list.Current is { IsParent: false } here ? here.DisplayName : null;
        _current = full;
        _path.Text = full;
        // a quiet reload (after an operation, or while a copy fills the folder) does not
        // blink "Reading..." every time
        if (!quiet) _info.Text = "Reading...";
        if (pathChanged) PathChanged?.Invoke(this);

        // Marks and worked-out folder sizes belong to names, not to the objects of one
        // read - a reload of the same folder hands them on, so a refresh during a copy
        // does not wipe what was marked in the meantime.
        var carry = samePlace
            ? _all.Where(e => !e.IsParent && (e.Marked || e.ComputedSize != null))
                  .GroupBy(e => e.DisplayName, StringComparer.OrdinalIgnoreCase)
                  .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase)
            : null;

        Reading = true;
        var generation = ++_generation;
        // a step to another folder clears the old rows if the read takes a moment -
        // a reload keeps them, it is the same folder
        if (!samePlace && !quiet) StartLoading(full);
        var sortVersion = _sortVersion;
        var fresh = _freshSpace;
        _freshSpace = false;

        // A device folder shows what has arrived while the rest is still coming, with a
        // running count in the info line; leaving the folder stops the read.
        var shownPartial = false;
        // the name the cursor should land on may arrive in a later batch - until it has,
        // every batch looks for it again instead of keeping the cursor on the first row
        var landed = selectName == null;
        Action<List<FsEntry>>? partial = !Portable.IsDevicePath(full) ? null : found =>
        {
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke(() =>
            {
                if (generation != _generation || !_reading) return;   // a newer read, or the whole one, already won
                StopLoading();
                if (string.Equals(_arrived, full, StringComparison.OrdinalIgnoreCase)) CarryMarks(_all, found);
                _arrived = full;
                _all = sortVersion == _sortVersion ? found : Rearranged(found);   // order changed mid-read
                var keep = shownPartial && landed ? _list.Current?.DisplayName : selectName;
                shownPartial = true;
                ShowEntries(keep, fallbackIndex);
                if (!landed) landed = found.Any(e => string.Equals(e.DisplayName, selectName, StringComparison.OrdinalIgnoreCase));
                _info.Text = string.Format(CultureInfo.CurrentCulture, "Reading... {0:N0} files found",
                    found.Count(e => !e.IsDir));
            });
        };
        Func<bool>? cancelled = partial == null ? null : () => generation != _generation || IsDisposed;

        Task.Run(() =>
        {
            // anything Read does not expect (an odd name, a comparer upset by a sort changed
            // mid-read) is a failed read with its reason, not a crash of the window
            try { return Read(full, fresh, partial, cancelled); }
            catch (Exception ex) { return new Listing(new List<FsEntry>(), ex.Message, string.Empty) { NotFound = true }; }
        }).ContinueWith(t =>
        {
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke(() =>
            {
                if (generation != _generation) return;   // a newer read already won
                Reading = false;
                var blanked = StopLoading();
                var result = t.Result;
                if (shownPartial) CarryMarks(_all, result.Entries);

                if (result.NotFound)
                {
                    // a folder in the history that is gone - drop it, so the next step skips it
                    if (move == HistoryMove.Back && _back.Count > 0) _back.Pop();
                    if (move == HistoryMove.Forward && _forward.Count > 0) _forward.Pop();

                    // nothing there - stay where the panel was instead of emptying it
                    if (blanked) ShowEntries(leavingCursor, 0);   // the placeholder had cleared the old rows
                    _current = previous;
                    _path.Text = previous;
                    _info.Text = previousInfo == "Reading..." ? string.Empty : previousInfo;
                    if (!samePlace) PathChanged?.Invoke(this);
                    if (previousInfo == "Reading...") UpdateInfo();
                    SelectCurrentDrive();   // the box must not keep showing a drive the panel never reached
                    Status?.Invoke(result.Error ?? "Directory not found", true);
                    return;
                }

                _arrived = full;
                // a filter belongs to the folder it was typed in
                if (!samePlace && _filter.Length > 0)
                {
                    _filter = string.Empty;
                    _info.ForeColor = Theme.SurfaceDim;
                    _filterEdit.Visible = false;
                    _info.Visible = true;
                }
                _all = sortVersion == _sortVersion ? result.Entries : Rearranged(result.Entries);   // order changed mid-read
                if (carry is { Count: > 0 })
                {
                    foreach (var entry in _all)
                    {
                        if (entry.IsParent || !carry.TryGetValue(entry.DisplayName, out var old)) continue;
                        entry.Marked = old.Marked;
                        if (!entry.IsDir) continue;
                        // a size still being counted goes on being counted - the walk keeps
                        // running and the new row follows it (see _walks), it is not final yet
                        entry.Sizing = old.Sizing;
                        if (old.ComputedSize != null) entry.ComputedSize = old.ComputedSize;
                        entry.SizeIncomplete = old.SizeIncomplete;
                    }
                    // the read sorted folders without their walked sizes
                    if (_sortKey == SortKey.Size) _all = Rearranged(_all);
                }
                ShowEntries(shownPartial && landed ? _list.Current?.DisplayName ?? selectName : selectName, fallbackIndex);
                _free.Text = result.Free;
                FillDrives();

                // History: only a real change of folder counts - a reload does not
                if (!samePlace)
                {
                    var left = previous.Length > 0 ? new Visit(previous, leavingCursor) : null;
                    switch (move)
                    {
                        case HistoryMove.Back:
                            if (_back.Count > 0) _back.Pop();
                            if (left != null) _forward.Push(left);
                            break;
                        case HistoryMove.Forward:
                            if (_forward.Count > 0) _forward.Pop();
                            if (left != null) _back.Push(left);
                            break;
                        default:
                            if (left != null) _back.Push(left);
                            _forward.Clear();   // a new way forks off the old one
                            break;
                    }
                    RememberRecent(full);
                }
                // A quiet reload follows an operation that has already said how it went.
                // A quick read says nothing at all - an empty message would wipe what the
                // operation just said ("Created ...", "Renamed ...") before anyone read it.
                if (result.Error != null) Status?.Invoke(result.Error, true);
                else if (!quiet && result.Timing.Length > 0) Status?.Invoke(result.Timing, false);
            });
        });
    }

    /// <summary>Everything the last read found, the rows a filter hides included.</summary>
    public IReadOnlyList<FsEntry> AllEntries => _all;

    /// <summary>A read of the folder is on its way - a refresh on a timer waits for it instead of piling up.</summary>
    public bool Reading
    {
        get => _reading || _picking;
        private set => _reading = value;
    }

    private bool _reading;
    private bool _picking;

    /// <summary>
    /// Navigates once <paramref name="pick"/> has chosen where to - on a worker thread,
    /// since choosing means asking a disk or a share whether a folder is still there. At
    /// start that is the folder of the last session, which may be on a drive that is gone.
    /// </summary>
    public void NavigateWhenPicked(Func<string> pick)
    {
        _picking = true;
        Task.Run(pick).ContinueWith(t =>
        {
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke(() =>
            {
                _picking = false;
                Navigate(t.Result);
            });
        });
    }

    /// <summary>Reads the folder again. Quiet leaves the status line alone unless the read fails.</summary>
    public void Reload(bool quiet = false)
    {
        _freshSpace = true;
        var keep = _list.Current?.DisplayName;
        var row = _list.SelectedIndices.Count > 0 ? _list.SelectedIndices[0] : 0;
        Navigate(_current, keep, row, quiet);
    }

    public void GoUp()
    {
        if (NetPath.TryGetServerRoot(_current, out _)) return;   // nothing sits above a server
        if (Portable.IsDevicePath(_current))
        {
            // the device itself is the top, as a drive root is
            var up = Portable.Parent(_current);
            if (up != null) Navigate(up, Portable.LastName(_current));
            return;
        }

        var parent = Directory.GetParent(_current);
        if (parent != null)
        {
            Navigate(parent.FullName, new DirectoryInfo(_current).Name);
            return;
        }

        // the root of a share - step out to the server and its other shares
        if (!NetPath.IsUnc(_current)) return;
        var parts = _current.TrimStart('\\').Split('\\');
        Navigate(NetPath.ServerRoot(parts[0]), parts.Length > 1 ? parts[1] : null);
    }

    public void GoRoot()
    {
        var root = NetPath.RootOf(_current);
        if (root.Length > 0) Navigate(root);
    }

    private void Activate()
    {
        var entry = _list.Current;
        if (entry == null) return;

        if (entry.IsParent) { GoUp(); return; }
        if (entry.IsDir || entry.IsZip) { Navigate(entry.FullPath); return; }   // a ZIP opens like a folder
        if (entry.IsShortcut) { FollowShortcut(entry, runOtherwise: true); return; }
        FileActivated?.Invoke(entry);
    }

    /// <summary>
    /// A shortcut to a folder (or a ZIP) is followed in the panel; one to a program or a
    /// document is run as before when <paramref name="runOtherwise"/> says so. The link is
    /// read off this thread - its target may sit on a share that is slow to answer.
    /// </summary>
    private void FollowShortcut(FsEntry entry, bool runOtherwise)
    {
        var from = _current;
        Task.Run(() => Shortcut.PanelTarget(entry.FullPath)).ContinueWith(t =>
        {
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke(() =>
            {
                if (!string.Equals(from, _current, StringComparison.OrdinalIgnoreCase)) return;   // the user moved on
                var target = t.IsFaulted ? null : t.Result;
                if (target != null) Navigate(target);
                else if (runOtherwise) FileActivated?.Invoke(entry);
            });
        });
    }

    /// <summary>What one directory read produced. Free space is measured here too - on a
    /// dead share the query blocks, and the UI thread must not be the one waiting.</summary>
    private sealed record Listing(List<FsEntry> Entries, string? Error, string Free)
    {
        /// <summary>The path is not there at all - the panel stays where it was.</summary>
        public bool NotFound { get; init; }

        /// <summary>Said in the status line when the read was slow enough to notice.</summary>
        public string Timing { get; init; } = string.Empty;
    }

    /// <summary>Set by Reload, so F2 always asks the disk again rather than reading the cache.</summary>
    private bool _freshSpace = true;

    /// <summary>
    /// Why a path could not be opened. An empty DVD or card drive is there, just has
    /// nothing in it - "not found" would read like the drive letter itself is wrong.
    /// </summary>
    private static string NotFoundMessage(string path)
    {
        try
        {
            var root = Path.GetPathRoot(path);
            if (!string.IsNullOrEmpty(root) && !NetPath.IsUnc(root))
            {
                var drive = new DriveInfo(root);
                if (!drive.IsReady)
                    return drive.DriveType is DriveType.CDRom or DriveType.Removable
                        ? $"Drive {root.TrimEnd('\\')} is not ready - no disc or card inserted"
                        : $"Drive {root.TrimEnd('\\')} is not ready";
            }
        }
        catch
        {
            // a letter that does not exist at all - the plain message says it
        }
        return $"Directory not found: {path}";
    }

    /// <summary>Runs on a worker thread. Returns whatever it managed to read plus an optional error.</summary>
    private Listing Read(string path, bool freshSpace, Action<List<FsEntry>>? partial = null, Func<bool>? cancelled = null)
    {
        if (NetPath.TryGetServerRoot(path, out var server)) return ReadServer(server);
        if (Portable.IsDevicePath(path)) return ReadDevice(path, partial, cancelled);
        if (ZipFolder.TrySplit(path, out var archive, out var inner)) return ReadArchive(path, archive, inner, freshSpace);

        var clock = System.Diagnostics.Stopwatch.StartNew();
        if (!LongPath.DirectoryExists(path))
            return new Listing(new List<FsEntry>(), NotFoundMessage(path), string.Empty) { NotFound = true };

        var entries = new List<FsEntry>();
        string? error = null;

        var parent = Directory.GetParent(path);
        if (parent != null)
        {
            entries.Add(new FsEntry
            {
                DisplayName = "..",
                FullPath = parent.FullName,
                NamePart = "..",
                ExtPart = string.Empty,
                IsDir = true,
                IsParent = true
            });
        }
        else if (NetPath.IsUnc(path))
        {
            // The root of a share has no parent as far as the framework is concerned;
            // one step up from it is the server and its other shares.
            var host = path.TrimStart('\\').Split('\\')[0];
            entries.Add(new FsEntry
            {
                DisplayName = "..",
                FullPath = NetPath.ServerRoot(host),
                NamePart = "..",
                ExtPart = string.Empty,
                IsDir = true,
                IsParent = true
            });
        }

        var dirs = new List<FsEntry>();
        var files = new List<FsEntry>();
        try
        {
            // A folder deeper than 260 characters only opens with the \\?\ prefix. The entries
            // get their paths from the plain one - FullName would carry the prefix onwards.
            foreach (var info in new DirectoryInfo(LongPath.Prefix(path)).EnumerateFileSystemInfos())
            {
                try
                {
                    if (!AppOptions.ShowHidden &&
                        (info.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0)
                        continue;

                    if ((info.Attributes & FileAttributes.Directory) != 0)
                    {
                        dirs.Add(new FsEntry
                        {
                            DisplayName = info.Name,
                            FullPath = Path.Combine(path, info.Name),
                            NamePart = info.Name,
                            ExtPart = string.Empty,
                            IsDir = true,
                            Modified = info.LastWriteTime,
                            Attributes = info.Attributes
                        });
                    }
                    else
                    {
                        var (name, ext) = FsEntry.Split(info.Name);
                        files.Add(new FsEntry
                        {
                            DisplayName = info.Name,
                            FullPath = Path.Combine(path, info.Name),
                            NamePart = name,
                            ExtPart = ext,
                            IsDir = false,
                            Size = ((FileInfo)info).Length,
                            Modified = info.LastWriteTime,
                            Attributes = info.Attributes
                        });
                    }
                }
                catch (IOException)
                {
                    // a single unreadable entry must not kill the whole listing
                }
            }
        }
        catch (UnauthorizedAccessException)
        {
            error = $"Access denied: {path}";
        }
        catch (Exception ex)
        {
            error = $"{path}: {ex.Message}";
        }

        dirs.Sort(Compare);
        files.Sort(Compare);
        entries.AddRange(dirs);
        entries.AddRange(files);

        var listed = clock.ElapsedMilliseconds;
        var free = FreeText(path, freshSpace);
        var total = clock.ElapsedMilliseconds;

        // a slow share is worth saying out loud, with the split between the two calls -
        // otherwise there is no way to tell which of them the wait came from
        var timing = total >= 750
            ? $"{entries.Count} items - {total / 1000.0:0.0} s (listing {listed / 1000.0:0.0} s, free space {(total - listed) / 1000.0:0.0} s)"
            : string.Empty;

        return new Listing(entries, error, free) { Timing = timing };
    }

    /// <summary>A folder inside a ZIP archive - its rows come from the archive's table of contents.</summary>
    private Listing ReadArchive(string path, string archive, string inner, bool freshSpace)
    {
        var found = ZipFolder.List(path, archive, inner, out var error);
        if (found == null)
            return new Listing(new List<FsEntry>(), error ?? $"Not in the archive: {path}", string.Empty) { NotFound = true };

        var entries = found.Where(e => e.IsParent).ToList();
        var dirs = found.Where(e => e.IsDir && !e.IsParent).ToList();
        var files = found.Where(e => !e.IsDir).ToList();
        dirs.Sort(Compare);
        files.Sort(Compare);
        entries.AddRange(dirs);
        entries.AddRange(files);
        return new Listing(entries, null, FreeText(archive, freshSpace));
    }

    /// <summary>The panel shows the inside of a ZIP archive - read only.</summary>
    public bool InArchive => ZipFolder.IsInside(_current);

    /// <summary>
    /// A folder on a phone or camera, read through the shell. Slow by nature - MTP answers
    /// one question at a time - which is why it is on a worker thread like everything else.
    /// </summary>
    private Listing ReadDevice(string path, Action<List<FsEntry>>? partial, Func<bool>? cancelled)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Portable.Listing listing;
        try
        {
            // a phone hands over the first thousand items at once and the rest slowly -
            // what has arrived goes to the panel as it arrives (see Portable.List)
            listing = Portable.List(path,
                partial == null ? null : found => partial(ArrangeDevice(path, found)),
                cancelled);
        }
        catch (Exception ex)
        {
            return new Listing(new List<FsEntry>(), $"{Portable.Describe(path)}: {ex.Message}", string.Empty) { NotFound = true };
        }
        if (listing.NotFound)
            return new Listing(new List<FsEntry>(), listing.Error, string.Empty) { NotFound = true };

        var entries = ArrangeDevice(path, listing.Entries);
        var ms = clock.ElapsedMilliseconds;
        var timing = ms >= 750 ? $"{entries.Count} items - {ms / 1000.0:0.0} s from the device" : string.Empty;
        return new Listing(entries, listing.Error, listing.Free) { Timing = timing };
    }

    /// <summary>
    /// Rows an operation put into this folder on a phone, placed by hand - reading the
    /// folder again would cost a minute. The device's own read (F2) is the truth; these rows
    /// carry no shell id, so an operation on one of them looks it up by name.
    /// </summary>
    public void AddEntries(IEnumerable<FsEntry> entries, string? select)
    {
        var fresh = entries.ToList();
        if (fresh.Count == 0) return;
        var names = new HashSet<string>(fresh.Select(e => e.DisplayName), StringComparer.OrdinalIgnoreCase);
        var kept = _all.Where(e => e.IsParent || !names.Contains(e.DisplayName)).ToList();   // an overwrite replaces the row
        kept.AddRange(fresh);
        _all = Rearranged(kept);
        ShowEntries(select ?? _list.Current?.DisplayName, 0);
    }

    /// <summary>Rows an operation took out of this folder on a phone - see <see cref="AddEntries"/>.</summary>
    public void RemoveEntries(IEnumerable<string> names)
    {
        var gone = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
        var row = _list.SelectedIndices.Count > 0 ? _list.SelectedIndices[0] : 0;
        _all = _all.Where(e => e.IsParent || !gone.Contains(e.DisplayName)).ToList();
        var keep = _list.Current is { } current && !gone.Contains(current.DisplayName) ? current.DisplayName : null;
        ShowEntries(keep, row);
    }

    /// <summary>Panel order again after rows came or went: "..", folders, files, each sorted.</summary>
    private List<FsEntry> Rearranged(List<FsEntry> entries)
    {
        var result = new List<FsEntry>(entries.Count);
        result.AddRange(entries.Where(e => e.IsParent));
        var dirs = entries.Where(e => e.IsDir && !e.IsParent).ToList();
        var files = entries.Where(e => !e.IsDir).ToList();
        dirs.Sort(Compare);
        files.Sort(Compare);
        result.AddRange(dirs);
        result.AddRange(files);
        return result;
    }

    /// <summary>Marks belong to names: rows replaced by a fuller read of the same folder keep them.</summary>
    private static void CarryMarks(List<FsEntry> from, List<FsEntry> to)
    {
        var marked = new HashSet<string>(
            from.Where(e => e.Marked && !e.IsParent).Select(e => e.DisplayName), StringComparer.OrdinalIgnoreCase);
        if (marked.Count == 0) return;
        foreach (var e in to)
            if (!e.IsParent && marked.Contains(e.DisplayName)) e.Marked = true;
    }

    /// <summary>The rows of a device folder in panel order: "..", then folders, then files, both sorted.</summary>
    private List<FsEntry> ArrangeDevice(string path, List<FsEntry> found)
    {
        var entries = new List<FsEntry>(found.Count + 1);
        var parent = Portable.Parent(path);
        if (parent != null)
        {
            entries.Add(new FsEntry
            {
                DisplayName = "..",
                FullPath = parent,
                NamePart = "..",
                ExtPart = string.Empty,
                IsDir = true,
                IsParent = true
            });
        }

        var dirs = found.Where(e => e.IsDir).ToList();
        var files = found.Where(e => !e.IsDir).ToList();
        dirs.Sort(Compare);
        files.Sort(Compare);
        entries.AddRange(dirs);
        entries.AddRange(files);
        return entries;
    }

    /// <summary>
    /// The listing of a bare \\server: every disk share it advertises, shown as folders.
    /// </summary>
    private Listing ReadServer(string server)
    {
        var (shares, error) = NetPath.EnumerateShares(server);
        var entries = new List<FsEntry>();

        foreach (var share in shares)
        {
            var name = share.TrimEnd('\\');
            var slash = name.LastIndexOf('\\');
            if (slash >= 0) name = name.Substring(slash + 1);

            entries.Add(new FsEntry
            {
                DisplayName = name,
                FullPath = share.TrimEnd('\\'),
                NamePart = name,
                ExtPart = string.Empty,
                IsDir = true
            });
        }

        entries.Sort(Compare);
        if (entries.Count == 0 && error == null)
            error = $@"\\{server} offers no shares you can open.";

        return new Listing(entries, error, string.Empty);
    }

    /// <summary>Free space per volume, with the last answer kept for a short while.</summary>
    private static readonly Dictionary<string, (string Text, DateTime When)> SpaceCache =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Free space of whatever holds <paramref name="path"/>, ready for the drive bar. The
    /// figure hardly moves while walking through folders, so it is kept for ten seconds -
    /// over SMB every query is a round trip, and one per folder is one too many. F2 and
    /// the other reread keys ask again.
    /// </summary>
    private static string FreeText(string path, bool fresh)
    {
        var root = NetPath.RootOf(path);
        if (root.Length == 0) return string.Empty;

        lock (SpaceCache)
        {
            if (!fresh && SpaceCache.TryGetValue(root, out var cached)
                && DateTime.UtcNow - cached.When < TimeSpan.FromSeconds(10))
                return cached.Text;
        }

        var text = NetPath.TryGetSpace(root, out var free, out var total)
            ? $"{Format.Bytes(free)} free of {Format.Bytes(total)}"
            : string.Empty;

        lock (SpaceCache) SpaceCache[root] = (text, DateTime.UtcNow);
        return text;
    }

    private int Compare(FsEntry a, FsEntry b)
    {
        // Sorted by size, a folder whose size is not known has no place in the order: such
        // folders follow the counted ones, by name, whichever way the column is sorted.
        if (_sortKey == SortKey.Size && !(a.SizeKnown && b.SizeKnown))
        {
            if (a.SizeKnown != b.SizeKnown) return a.SizeKnown ? -1 : 1;
            var byName = NameOrder(a.DisplayName, b.DisplayName);
            return byName != 0 ? byName : string.CompareOrdinal(a.DisplayName, b.DisplayName);
        }

        var result = _sortKey switch
        {
            SortKey.Ext => NameOrder(a.ExtPart, b.ExtPart),
            SortKey.Size => a.Shown.CompareTo(b.Shown),   // a walked folder sorts by its total
            SortKey.Date => a.Modified.CompareTo(b.Modified),
            _ => 0
        };
        if (result == 0) result = NameOrder(a.DisplayName, b.DisplayName);
        // names the culture calls equal still need one fixed order, or they swap on every reload
        if (result == 0) result = string.CompareOrdinal(a.DisplayName, b.DisplayName);
        return _sortAscending ? result : -result;
    }

    /// <summary>
    /// Names in the order of the user's Windows language, as Total Commander sorts them by
    /// default: _ and other punctuation before digits and letters, accented letters next to
    /// their base (c, č, d - and ch after h in Czech). OrdinalIgnoreCase compared upper-cased
    /// codes instead, which put _ (0x5F) after Z (0x5A).
    /// </summary>
    private static int NameOrder(string a, string b) =>
        string.Compare(a, b, CultureInfo.CurrentCulture, CompareOptions.IgnoreCase);

    private void OnColumnClick(object? sender, ColumnClickEventArgs e)
    {
        var key = e.Column switch
        {
            1 => SortKey.Ext,
            2 => SortKey.Size,
            3 => SortKey.Date,
            _ => SortKey.Name
        };
        ToggleSort(key);
    }

    public SortKey SortKey => _sortKey;
    public bool SortAscending => _sortAscending;

    /// <summary>Ctrl+F3..F6 and the header click: the same key again flips the direction.</summary>
    public void ToggleSort(SortKey key)
    {
        if (key == _sortKey) _sortAscending = !_sortAscending;
        else { _sortKey = key; _sortAscending = true; }
        _list.ShowSort(_sortKey, _sortAscending);
        Resort();
    }

    /// <summary>
    /// Bumped on every change of order. A read sorts its rows on the worker thread with
    /// the order of that moment; if the order changed while the read was on its way, the
    /// rows are sorted again when they arrive (see NavigateTo).
    /// </summary>
    private int _sortVersion;

    /// <summary>
    /// A new order is the rows already held, sorted again - never a new read. On a phone
    /// a read takes minutes; sorting the rows in memory takes a moment. Cursor and marks
    /// stay on the same names.
    /// </summary>
    private void Resort()
    {
        _sortVersion++;
        var keep = _list.Current?.DisplayName;
        _all = Rearranged(_all);
        ShowEntries(keep, 0);
    }

    /// <summary>Sets the order without rereading - used before the first Navigate.</summary>
    public void SetSort(SortKey key, bool ascending)
    {
        _sortKey = key;
        _sortAscending = ascending;
        _list.ShowSort(key, ascending);
    }

    // ---- drives and info ------------------------------------------------------------

    /// <summary>Last known label per drive root, shared by both panels.</summary>
    private static readonly Dictionary<string, string> DriveLabels =
        new(StringComparer.OrdinalIgnoreCase);

    private int _labelGeneration;

    /// <summary>
    /// (Re)builds the drive box. The list only changes when the panel moves to another
    /// root or when Windows says a volume came or went, so a plain walk through folders
    /// costs nothing. The letters come straight away (GetLogicalDrives does not touch
    /// the volumes); labels are asked on worker threads, one per drive, because a
    /// network map waking up or an optical drive spinning up holds IsReady for seconds -
    /// on the UI thread that froze the window at startup.
    /// </summary>
    private void FillDrives(bool force = false, bool lookForDevices = true)
    {
        var root = NetPath.RootOf(_current);
        if (!force && _drives.Items.Count > 0 &&
            string.Equals(root, _drivesRoot, StringComparison.OrdinalIgnoreCase))
            return;

        _drivesRoot = root;
        DriveInfo[] drives;
        try
        {
            drives = DriveInfo.GetDrives();
        }
        catch
        {
            drives = new DriveInfo[0];
        }

        _fillingDrives = true;
        try
        {
            _drives.Items.Clear();
            var selected = -1;

            // A share has no drive letter, so it gets its own entry at the top for as
            // long as the panel sits on it.
            if (NetPath.IsUnc(root))
            {
                _drives.Items.Add(new DriveItem(root, root.TrimEnd('\\')));
                selected = 0;
            }

            foreach (var drive in drives)
            {
                string? label;
                lock (DriveLabels) DriveLabels.TryGetValue(drive.Name, out label);
                _drives.Items.Add(new DriveItem(drive.Name, label ?? drive.Name.TrimEnd('\\')));
                if (string.Equals(drive.Name, root, StringComparison.OrdinalIgnoreCase))
                    selected = _drives.Items.Count - 1;
            }

            // Phones and cameras on a cable come after the drives - what the last look at
            // This PC found; a fresh look runs below and rebuilds the box if it differs.
            var devices = Portable.Known;
            if (Portable.IsDevicePath(root) &&
                !devices.Any(d => string.Equals(Portable.Prefix + d.Name, root, StringComparison.OrdinalIgnoreCase)))
            {
                _drives.Items.Add(new DriveItem(root, $"{Portable.DeviceName(root)} [device]"));
                selected = _drives.Items.Count - 1;
            }
            foreach (var device in devices)
            {
                var deviceRoot = Portable.Prefix + device.Name;
                _drives.Items.Add(new DriveItem(deviceRoot, $"{device.Name} [device]"));
                if (string.Equals(deviceRoot, root, StringComparison.OrdinalIgnoreCase))
                    selected = _drives.Items.Count - 1;
            }
            _drives.SelectedIndex = selected;
        }
        finally
        {
            _fillingDrives = false;
        }

        var generation = ++_labelGeneration;
        if (lookForDevices) RefreshDevices(generation);
        foreach (var drive in drives)
        {
            var d = drive;
            Task.Run(() => DriveLabel(d)).ContinueWith(t =>
            {
                lock (DriveLabels) DriveLabels[d.Name] = t.Result;
                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke(() =>
                {
                    if (generation == _labelGeneration) SetDriveLabel(d.Name, t.Result);
                });
            });
        }
    }

    /// <summary>
    /// Asks the shell which portable devices are plugged in - off the UI thread, a device
    /// may take a moment to say its name - and rebuilds the box when the answer differs
    /// from what it shows.
    /// </summary>
    private void RefreshDevices(int generation)
    {
        var before = Portable.Known;
        Task.Run(Portable.Devices).ContinueWith(t =>
        {
            if (t.IsFaulted || IsDisposed || !IsHandleCreated) return;
            var now = t.Result;
            var same = now.Count == before.Count &&
                       now.All(d => before.Any(b => string.Equals(b.Name, d.Name, StringComparison.OrdinalIgnoreCase)));
            if (same) return;
            BeginInvoke(() =>
            {
                if (generation == _labelGeneration) FillDrives(force: true, lookForDevices: false);
            });
        });
    }

    /// <summary>Runs on a worker thread - IsReady and VolumeLabel can block for seconds.</summary>
    private static string DriveLabel(DriveInfo drive)
    {
        var name = drive.Name.TrimEnd('\\');
        try
        {
            var ready = drive.IsReady;
            return ready && drive.VolumeLabel.Length > 0
                ? $"{name} [{drive.VolumeLabel}]"
                : !ready && drive.DriveType == DriveType.CDRom
                    ? $"{name} [no disc]"
                    : name;
        }
        catch
        {
            return name;
        }
    }

    private void SetDriveLabel(string root, string label)
    {
        for (var i = 0; i < _drives.Items.Count; i++)
        {
            if (_drives.Items[i] is not DriveItem d ||
                !string.Equals(d.Root, root, StringComparison.OrdinalIgnoreCase)) continue;
            if (d.Label == label) return;

            _fillingDrives = true;
            try
            {
                var selected = _drives.SelectedIndex;
                _drives.Items[i] = d with { Label = label };
                _drives.SelectedIndex = selected;
            }
            finally
            {
                _fillingDrives = false;
            }
            return;
        }
    }

    private void OnDriveChanged(object? sender, EventArgs e)
    {
        if (_fillingDrives || _drives.SelectedItem is not DriveItem item) return;
        if (string.Equals(NetPath.RootOf(_current), item.Root, StringComparison.OrdinalIgnoreCase)) return;
        Navigate(item.Root);
        FocusList();
    }

    /// <summary>Points the drive box back at the drive the panel is really on.</summary>
    private void SelectCurrentDrive()
    {
        var root = NetPath.RootOf(_current);
        _fillingDrives = true;
        try
        {
            _drives.SelectedIndex = -1;
            for (var i = 0; i < _drives.Items.Count; i++)
            {
                if (_drives.Items[i] is DriveItem d &&
                    string.Equals(d.Root, root, StringComparison.OrdinalIgnoreCase))
                {
                    _drives.SelectedIndex = i;
                    break;
                }
            }
        }
        finally
        {
            _fillingDrives = false;
        }
    }

    /// <summary>Opens the drive drop-down (Alt+F1 / Alt+F2).</summary>
    public void ShowDrives()
    {
        _drives.Focus();
        _drives.DroppedDown = true;
    }

    /// <summary>
    /// A volume arrived or went away. Rebuilds the drive box, and if the panel was
    /// standing on the drive that is gone, walks up to something that still exists.
    /// </summary>
    public void DrivesChanged()
    {
        FillDrives(force: true);
        if (_current.Length == 0 || NetPath.TryGetServerRoot(_current, out _)) return;

        if (Portable.IsDevicePath(_current))
        {
            // the cable may have been pulled - asked off this thread, the shell is slow about it
            var onDevice = _current;
            Task.Run(() => Portable.DeviceConnected(onDevice)).ContinueWith(t =>
            {
                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke(() =>
                {
                    if (!string.Equals(onDevice, _current, StringComparison.OrdinalIgnoreCase)) return;
                    if (!t.IsFaulted && t.Result)
                    {
                        if (!Reading && !Editing) Reload(quiet: true);
                        return;
                    }
                    var home = FirstLivingFolder(onDevice);
                    Status?.Invoke($"{Portable.DeviceName(onDevice)} is no longer connected - moved to {home}.", true);
                    Navigate(home);
                });
            });
            return;
        }

        // Not on this thread: the message comes for any device - a mouse, a headset - and
        // when the computer wakes up, and a share that does not answer would keep
        // Directory.Exists waiting long enough to freeze the whole window.
        var current = _current;
        Task.Run(() =>
        {
            try { return LongPath.DirectoryExists(current) || ZipFolder.IsInside(current) ? null : FirstLivingFolder(current); }
            catch { return null; }
        }).ContinueWith(t =>
        {
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke(() =>
            {
                // the user went somewhere else in the meantime - that wins
                if (!string.Equals(current, _current, StringComparison.OrdinalIgnoreCase)) return;
                var fallback = t.Result;
                if (fallback == null)
                {
                    // still there; quiet, so a plugged-in mouse does not blink "Reading..."
                    if (!Reading && !Editing) Reload(quiet: true);
                    return;
                }

                var gone = NetPath.RootOf(current);
                Status?.Invoke($"{gone.TrimEnd('\\')} is no longer there - moved to {fallback}.", true);
                Navigate(fallback);
            });
        });
    }

    /// <summary>
    /// Nearest folder above <paramref name="path"/> that still answers; the Windows drive
    /// if the whole branch went with the disk.
    /// </summary>
    internal static string FirstLivingFolder(string path)
    {
        if (Portable.IsDevicePath(path))
            return Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)) ?? @"C:\";

        var dir = Directory.GetParent(path);
        while (dir != null)
        {
            if (LongPath.DirectoryExists(dir.FullName)) return dir.FullName;
            dir = dir.Parent;
        }
        return Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)) ?? @"C:\";
    }

    private void UpdateInfo()
    {
        if (_list.IsLoading) return;   // the cleared list would say "0 files" over "Reading..."
        var entries = _list.Entries;
        var files = entries.Count(e => !e.IsDir);
        var dirs = entries.Count(e => e.IsDir && !e.IsParent);
        // a folder whose size was computed counts with it
        var total = entries.Where(e => !e.IsParent).Sum(e => e.Shown);

        var marked = entries.Where(e => e.Marked).ToList();
        var text = marked.Count > 0
            ? string.Format(CultureInfo.CurrentCulture,
                "{0} of {1} selected, {2} of {3}",
                marked.Count, files + dirs, Format.Bytes(marked.Sum(e => e.Shown)), Format.Bytes(total))
            : string.Format(CultureInfo.CurrentCulture,
                "{0} files, {1} dirs - {2}", files, dirs, Format.Bytes(total));

        if (_filter.Length > 0)
        {
            var hidden = _all.Count(e => !e.IsDir) - files;
            text = string.Format(CultureInfo.CurrentCulture, "filter {0}: {1} ({2} files hidden)", _filter, text, hidden);
        }
        _info.Text = text;
    }

    // ---- rename, sizes, marks -------------------------------------------------------

    /// <summary>Shift+F6 came back with a name. Same folder, so it is a rename whatever the volume.</summary>
    private void Rename(FsEntry entry, string newName)
    {
        if (Portable.IsDevicePath(_current))
        {
            Status?.Invoke("Renaming on a phone or camera is not available - copy it to a disk first (F5).", true);
            return;
        }
        if (newName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            Status?.Invoke($"\"{newName}\" is not a valid file name.", true);
            return;
        }

        var folder = _current;
        var target = Path.Combine(folder, newName);

        // One MoveFileEx without the replace flag: it refuses a name that is taken, lets a
        // change of case through (docs -> Docs, which Directory.Move turns down as "the
        // same path"), and runs off this thread - on a slow share it is a round trip.
        Task.Run(() => MoveFileEx(LongPath.Prefix(entry.FullPath), LongPath.Prefix(target), 0)
                ? 0 : Marshal.GetLastWin32Error())
            .ContinueWith(t =>
            {
                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke(() =>
                {
                    var error = t.Result;
                    if (error == 0)
                    {
                        Status?.Invoke($"Renamed {entry.DisplayName} to {newName}", false);
                        if (string.Equals(folder, _current, StringComparison.OrdinalIgnoreCase)) Navigate(_current, newName);
                    }
                    else if (error == ERROR_ALREADY_EXISTS || error == ERROR_FILE_EXISTS)
                        Status?.Invoke($"{newName} is already there.", true);
                    else
                        Status?.Invoke($"Cannot rename {entry.DisplayName}: {error.AsMessage()}", true);
                });
            });
    }

    private const int ERROR_FILE_EXISTS = 80;
    private const int ERROR_ALREADY_EXISTS = 183;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MoveFileEx(string from, string to, uint flags);

    /// <summary>Ctrl+PgDn - into the folder under the cursor, nothing for a file.</summary>
    public void EnterCurrent()
    {
        var entry = _list.Current;
        if (entry is { IsDir: true } or { IsZip: true }) Activate();
        else if (entry is { IsShortcut: true }) FollowShortcut(entry, runOtherwise: false);
    }

    /// <summary>Numpad + and -: mark or unmark by mask.</summary>
    public void MarkByMask(string mask, bool marked)
    {
        var regex = Wildcard.ToRegex(mask);
        _list.Mark(e => !e.IsDir && regex.IsMatch(e.DisplayName), marked);
    }

    /// <summary>
    /// Walks the folder under the cursor on a worker thread and shows the total where
    /// &lt;DIR&gt; was. Space does this on the way past; Alt+Shift+Enter does every folder.
    /// The row shows the running total and a spinner while the walk is still going, so a
    /// slow share does not look as if nothing happened.
    /// </summary>
    public void ComputeSize(FsEntry entry)
    {
        if (!entry.IsDir || entry.IsParent || entry.ComputedSize != null || entry.Sizing) return;
        if (NetPath.TryGetServerRoot(_current, out _)) return;   // shares are not folders
        if (Portable.IsDevicePath(_current)) return;             // a device answers too slowly to walk

        var path = entry.FullPath;
        if (entry.InArchive)
        {
            // the archive's table of contents has every size already - nothing to walk
            entry.ComputedSize = ZipFolder.SizeOf(path);
            if (_sortKey == SortKey.Size && _walks.Count == 0) Resort();
            else _list.RefreshRow(entry);
            UpdateInfo();
            return;
        }
        if (_walks.ContainsKey(path)) return;

        var folder = _current;
        entry.Sizing = true;
        entry.SizingProgress = 0;
        entry.ComputedSize = 0;
        entry.SizeIncomplete = false;
        _walks[path] = entry;
        _list.RefreshRow(entry);
        _sizeTimer.Start();

        // Given up only when the panel goes to another folder. A reread of this one - F2,
        // or every 1.5 s while a copy fills it - keeps the walk; the new row takes it over.
        var gaveUp = false;
        bool Abandoned() => gaveUp |= !string.Equals(_current, folder, StringComparison.OrdinalIgnoreCase);

        Task.Run(() => SizeOf(path, entry, Abandoned)).ContinueWith(t =>
        {
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke(() =>
            {
                _walks.Remove(path);
                // the rows on screen are another folder's - nothing of this walk is shown
                if (!string.Equals(_arrived, folder, StringComparison.OrdinalIgnoreCase)) return;
                // the row of the latest read, which may not be the object the walk started on
                var shown = _all.FirstOrDefault(e => string.Equals(e.FullPath, path, StringComparison.OrdinalIgnoreCase));
                if (shown != null)
                {
                    shown.Sizing = false;
                    if (gaveUp || t.IsFaulted)
                    {
                        // Given up for a step to another folder that then failed, so the panel
                        // is still here: back to <DIR>. Left as it was, the row kept its
                        // spinner for good and Space could not start the walk again.
                        shown.ComputedSize = null;
                        shown.SizeIncomplete = false;
                    }
                    else
                    {
                        shown.ComputedSize = t.Result;
                        shown.SizeIncomplete = entry.SizeIncomplete;
                        if (entry.SizeIncomplete) _denied.Add((shown.DisplayName, shown.NoAccess));
                    }
                }
                // the last walk ends the round even when its own row is gone meanwhile
                if (_walks.Count == 0) SayDenied();
                // Sorted by size: the order is put right once the last walk is done, not
                // after each one - rows jumping about while Alt+Shift+Enter runs are unreadable.
                if (_sortKey == SortKey.Size && _walks.Count == 0) Resort();
                else if (shown != null) _list.RefreshRow(shown);
                UpdateInfo();
            });
        });
    }

    /// <summary>Folders whose total came out short since the last message - one message per Alt+Shift+Enter.</summary>
    private readonly List<(string Name, bool NoAccess)> _denied = new();

    private void SayDenied()
    {
        if (_denied.Count == 0) return;
        var what = _denied.Count == 1
            ? _denied[0].Name
            : $"{_denied.Count} folders ({string.Join(", ", _denied.Take(3).Select(d => d.Name))}{(_denied.Count > 3 ? ", ..." : string.Empty)})";
        var closed = _denied.All(d => d.NoAccess);      // nothing at all could be read
        var mixed = !closed && _denied.Any(d => d.NoAccess);
        _denied.Clear();
        if (closed || mixed)
        {
            var problem = closed ? "no access, the size is not known" : "no access to all or some of what is inside, sizes marked ! are too small";
            Status?.Invoke(Elevation.IsAdmin
                ? $"{what}: {problem} - not even as administrator."
                : $"{what}: {problem}. Use Switch to admin (top bar) and count again.", true);
            return;
        }
        Status?.Invoke(Elevation.IsAdmin
            ? $"{what}: some folders inside could not be read even as administrator - the size marked ! is too small."
            : $"{what}: some folders inside are closed to this account - the size marked ! is too small. Switch to admin (top bar) counts them too.",
            true);
    }

    /// <summary>Folder sizes being counted, by path - the entry each walk adds its bytes to.</summary>
    private readonly Dictionary<string, FsEntry> _walks = new(StringComparer.OrdinalIgnoreCase);

    public void ComputeAllSizes()
    {
        // a copy: a size worked out on the spot (ZIP) resorts the list this loop walks
        foreach (var entry in _list.Entries.ToList()) ComputeSize(entry);
    }

    /// <summary>Ticks while any folder is being measured: copies the running totals into the rows.</summary>
    private readonly System.Windows.Forms.Timer _sizeTimer = new() { Interval = 100 };

    private void OnSizeTick(object? sender, EventArgs e)
    {
        var busy = false;
        foreach (var entry in _list.Entries)
        {
            if (!entry.Sizing) continue;
            busy = true;
            // after a reread the walk still counts into the row it started on
            var walker = _walks.TryGetValue(entry.FullPath, out var w) ? w : entry;
            entry.ComputedSize = Interlocked.Read(ref walker.SizingProgress);
            _list.RefreshRow(entry);
        }
        if (busy) { _list.SpinnerFrame++; UpdateInfo(); }
        else _sizeTimer.Stop();
    }

    // ---- reading placeholder ----------------------------------------------------------

    /// <summary>
    /// How long a read may take before the old rows give way to "Reading...". A local
    /// folder is back well inside it, so walking a disk does not blink.
    /// </summary>
    private static readonly TimeSpan LoadingDelay = TimeSpan.FromMilliseconds(250);

    private readonly System.Windows.Forms.Timer _loadTimer = new() { Interval = 100 };
    private DateTime _loadStarted;
    private string _loadPath = string.Empty;

    private void StartLoading(string path)
    {
        _loadPath = path;
        _loadStarted = DateTime.UtcNow;
        // already showing for a folder left before it arrived - just say the new one
        if (_list.IsLoading) _list.ShowLoading($"Reading {path}...");
        _loadTimer.Start();
    }

    /// <summary>Ends the placeholder. True when it had cleared the rows, so they must come back.</summary>
    private bool StopLoading()
    {
        _loadTimer.Stop();
        var shown = _list.IsLoading;
        _list.HideLoading();
        return shown;
    }

    private void OnLoadTick(object? sender, EventArgs e)
    {
        if (!_reading) { StopLoading(); return; }
        if (_list.IsLoading) _list.AdvanceLoading();
        else if (DateTime.UtcNow - _loadStarted >= LoadingDelay) _list.ShowLoading($"Reading {_loadPath}...");
    }

    /// <summary>
    /// Recursive, and it keeps going past a folder it may not enter. Every file found is
    /// added to the entry's running total straight away; the walk gives up once the panel
    /// has navigated elsewhere, so a huge tree is not walked for nothing.
    /// </summary>
    private static long SizeOf(string folder, FsEntry entry, Func<bool> abandoned)
    {
        long total = 0;
        try
        {
            var dir = new DirectoryInfo(LongPath.Prefix(folder));
            foreach (var file in dir.EnumerateFiles())
            {
                total += file.Length;
                Interlocked.Add(ref entry.SizingProgress, file.Length);
            }
            foreach (var sub in dir.EnumerateDirectories())
            {
                if (abandoned()) return total;
                if (LongPath.IsLink(Path.Combine(folder, sub.Name), sub.Attributes)) continue;   // a junction could loop
                total += SizeOf(Path.Combine(folder, sub.Name), entry, abandoned);
            }
        }
        catch (UnauthorizedAccessException)
        {
            // Not counted - but said, or another user's 100 GB profile shows as 0 and looks
            // like the truth. Without elevation that is every profile on a second Windows disk.
            entry.SizeIncomplete = true;
        }
        catch (IOException)
        {
            // gone while walked, or a broken entry - nothing to count, nothing to warn about
        }
        return total;
    }

    private sealed record DriveItem(string Root, string Label)
    {
        public override string ToString() => Label;
    }
}
