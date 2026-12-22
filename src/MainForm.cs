using System.Diagnostics;
using System.Runtime.InteropServices;

namespace MHCommander;

public sealed class MainForm : Form
{
    /// <summary>The signature shown bottom right. Never repeat this string elsewhere.</summary>
    public const string Copyright = "(C) MHSW.NET";

    /// <summary>Taken from the assembly, so it follows &lt;Version&gt; in the .csproj.</summary>
    private static string VersionText
    {
        get
        {
            var v = typeof(MainForm).Assembly.GetName().Version;
            return v == null ? "v.1.0.0" : $"v.{v.Major}.{v.Minor}.{v.Build}";
        }
    }

    private readonly FilePanel _left = new();
    private readonly FilePanel _right = new();
    private readonly Label _status = new();
    private FilePanel _activePanel;

    // everything that has to be recoloured when the theme flips
    private readonly List<Panel> _hosts = new();
    private readonly List<Button> _buttons = new();
    private readonly List<Label> _footerLabels = new();
    private readonly List<CheckBox> _checks = new();
    private SplitContainer? _split;
    private TableLayoutPanel? _root;
    private readonly CheckBox _chkDark = new ThemeCheck();
    private readonly CheckBox _chkHidden = new ThemeCheck();
    private readonly SupportButton _support = new();

    // the version in the footer; after a successful update check it also says what is new
    private readonly Label _versionLabel = new();
    private string? _updateUrl;

    // the command line under the panels, and the menu the right button opens
    private readonly Label _cmdPrompt = new();
    private readonly TextBox _cmdLine = new();
    private readonly ShellButton _shell = new();
    private readonly ContextMenuStrip _menu = new();
    private int _historyIndex = -1;

    public MainForm()
    {
        // as Explorer and the console say it - an elevated window should not pass for a plain one
        Text = Elevation.IsAdmin ? "MHCommander (Administrator)" : "MHCommander";
        Font = Theme.UiFont;
        AppIcon.Apply(this);

        // Without this the window comes up scaled to 0.8 on a 125 % display: the rows
        // shrink while the text does not, and everything ends up clipped.
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        MinimumSize = new Size(900, 560);
        Size = new Size(1180, 800);
        StartPosition = FormStartPosition.CenterScreen;

        // where the window stood last time - but only on a screen that is still there
        if (Settings.WindowBounds is { } saved &&
            Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(saved)))
        {
            StartPosition = FormStartPosition.Manual;
            Bounds = saved;
        }
        if (Settings.WindowMaximized) WindowState = FormWindowState.Maximized;
        BackColor = Theme.Plane;
        KeyPreview = true;
        _activePanel = _left;

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6 };
        _root = root;

        // Placeholders - ApplyMetrics measures them from the real text once the window
        // knows its display. Fixed pixel rows clip their contents on a scaled screen.
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));    // toolbar
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));    // panels
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));    // command line
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));    // status line
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));    // function keys
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));    // footer

        _hosts.Add(root);

        root.Controls.Add(BuildToolbar(), 0, 0);
        root.Controls.Add(BuildPanels(), 0, 1);
        root.Controls.Add(BuildCommandLine(), 0, 2);
        root.Controls.Add(BuildStatus(), 0, 3);
        root.Controls.Add(BuildFunctionKeys(), 0, 4);
        root.Controls.Add(BuildFooter(), 0, 5);
        Controls.Add(root);
        BuildMenu();

        Theme.Changed += ApplyTheme;
        Theme.Changed += SaveOptions;
        AppOptions.Changed += ReloadBothPanels;
        AppOptions.Changed += SaveOptions;
        _deviceSettle.Tick += OnDevicesSettled;
        ApplyTheme();

        Shown += (_, _) => FitToScreen();
    }

    /// <summary>
    /// Guards both the default 1180x800 and a bounds restored from a bigger screen -
    /// either can be larger than the desktop of a 1080p screen running at 125 %, where
    /// the app only has 1536x826 to work with.
    /// </summary>
    private void FitToScreen()
    {
        if (WindowState != FormWindowState.Normal) return;

        var area = Screen.FromControl(this).WorkingArea;
        if (Width <= area.Width && Height <= area.Height) return;

        Size = new Size(Math.Min(Width, area.Width), Math.Min(Height, area.Height));
        Location = new Point(area.X + (area.Width - Width) / 2, area.Y + (area.Height - Height) / 2);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        DropDeviceCache();
        Theme.Changed -= ApplyTheme;
        Theme.Changed -= SaveOptions;
        AppOptions.Changed -= ReloadBothPanels;
        AppOptions.Changed -= SaveOptions;
        _deviceSettle.Stop();
        _deviceSettle.Dispose();
        _jobTick.Stop();
        _jobTick.Dispose();
        _refreshTick.Stop();
        _refreshTick.Dispose();
        _lateRefresh.Stop();
        _lateRefresh.Dispose();
        _netRefresh.Stop();
        _netRefresh.Dispose();
        base.OnFormClosed(e);
    }

    /// <summary>
    /// Heights of the fixed rows, measured from the text that goes in them plus padding
    /// converted to the current display. Run at start-up and on every DPI change.
    /// </summary>
    private void ApplyMetrics()
    {
        if (_root == null) return;

        var line = TextRenderer.MeasureText("Xgy", Font).Height;
        var small = TextRenderer.MeasureText("Xgy", Theme.SmallFont).Height;
        var button = _buttons.Count > 0 ? _buttons[0].PreferredSize.Height : line + LogicalToDeviceUnits(12);

        // the cup paints itself, so nothing else can work its size out for it
        _support.Size = new Size(_support.PreferredWidth, button);

        _root.RowStyles[0].Height = button + LogicalToDeviceUnits(10);   // toolbar
        _root.RowStyles[2].Height = _cmdLine.PreferredHeight + LogicalToDeviceUnits(8);   // command line
        _root.RowStyles[3].Height = small + LogicalToDeviceUnits(6);     // status line
        _root.RowStyles[4].Height = button + LogicalToDeviceUnits(4);    // function keys: 1 px bar padding above and below, 2 px air
        _root.RowStyles[5].Height = small + LogicalToDeviceUnits(16);    // footer, 8 px of air below

        _left.ApplyMetrics();
        _right.ApplyMetrics();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        ApplyMetrics();
    }

    private const int WM_DPICHANGED = 0x02E0;

    /// <summary>
    /// The window is per monitor v2 through app.manifest, so Windows sends this when it
    /// is dragged to a display with different scaling. Windows Forms on .NET Framework
    /// only raises <see cref="OnDpiChanged"/> when an app.config opts in, and the release
    /// is meant to stay a single file - so the message is taken straight from the queue.
    /// lParam points at the window rectangle Windows suggests for the new display.
    /// </summary>
    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);

        if (m.Msg == WM_DEVICECHANGE) { OnDeviceChange(m.WParam.ToInt64()); return; }
        if (m.Msg != WM_DPICHANGED || m.LParam == IntPtr.Zero) return;

        var suggested = Marshal.PtrToStructure<Rect>(m.LParam);
        SetWindowPos(Handle, IntPtr.Zero, suggested.Left, suggested.Top,
            suggested.Right - suggested.Left, suggested.Bottom - suggested.Top,
            SWP_NOZORDER | SWP_NOACTIVATE);

        ApplyMetrics();
    }

    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;

    // Windows broadcasts these to every top-level window; nothing has to be registered
    // for them. A plugged-in stick sends several in a row, so the work is debounced.
    private const int WM_DEVICECHANGE = 0x0219;
    private const int DBT_DEVICEARRIVAL = 0x8000;
    private const int DBT_DEVICEREMOVECOMPLETE = 0x8004;
    private const int DBT_DEVNODES_CHANGED = 0x0007;

    private readonly System.Windows.Forms.Timer _deviceSettle = new() { Interval = 400 };

    private void OnDeviceChange(long what)
    {
        if (what != DBT_DEVICEARRIVAL && what != DBT_DEVICEREMOVECOMPLETE && what != DBT_DEVNODES_CHANGED)
            return;

        _deviceSettle.Stop();    // restart the wait, the burst is not over yet
        _deviceSettle.Start();
    }

    /// <summary>
    /// Runs once the volume messages stop coming: both drive boxes are rebuilt, and a
    /// panel left standing on a disk that was pulled out moves somewhere that exists.
    /// </summary>
    private void OnDevicesSettled(object? sender, EventArgs e)
    {
        _deviceSettle.Stop();
        _left.DrivesChanged();
        _right.DrivesChanged();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        ApplyMetrics();
        _left.SetSort(Settings.LeftSort, Settings.LeftAscending);
        _right.SetSort(Settings.RightSort, Settings.RightAscending);
        _left.SetRecent(Settings.LeftRecent);
        _right.SetRecent(Settings.RightRecent);
        // the last session's folders may sit on a drive that is gone - looked for off this thread
        var leftHome = Environment.CurrentDirectory;
        var rightHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var leftLast = Settings.LeftPath;
        var rightLast = Settings.RightPath;
        _left.NavigateWhenPicked(() => StartPath(leftLast, leftHome));
        _right.NavigateWhenPicked(() => StartPath(rightLast, rightHome));
        SetActive(_left);
        _left.FocusList();
        Say("Tab switches panels, Enter opens, Backspace goes up. Space or Insert marks files.", false);
        RevealWhenReady();
    }

    /// <summary>False until the window has been put on screen for the first time.</summary>
    private bool _revealed;

    /// <summary>
    /// The window is cloaked from OnHandleCreated on, so the screen never shows it
    /// half-built - a few dozen child windows painting one after another, then the first
    /// listings dropping in. It is uncloaked once both panels have their first listing,
    /// or after a short wait if a slow share keeps one of them reading.
    /// </summary>
    private void RevealWhenReady()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var timer = new System.Windows.Forms.Timer { Interval = 10 };
        timer.Tick += (_, _) =>
        {
            if ((_left.Reading || _right.Reading) && clock.ElapsedMilliseconds < 600) return;
            timer.Dispose();
            Reveal();
        };
        timer.Start();
    }

    private void Reveal()
    {
        if (_revealed) return;
        _revealed = true;

        // every child paints now, while still hidden - then the whole frame goes up at once
        RedrawWindow(Handle, IntPtr.Zero, IntPtr.Zero,
            RDW_INVALIDATE | RDW_ERASE | RDW_FRAME | RDW_ALLCHILDREN | RDW_UPDATENOW);
        Chrome.Cloak(this, false);

        // after the window is up and painted, not in the middle of showing it
        if (!Settings.StartMenuOffered) BeginInvoke(new Action(OfferStartMenu));
        // the copy started by Switch to admin is the same session - one start, one check
        if (Settings.CheckUpdates && !Elevation.Restarted) StartUpdateCheck(announce: false);
    }

    // ---- update check -------------------------------------------------------------------

    /// <summary>
    /// Asks mhsw.net for the latest version, off the UI thread, and reports back through
    /// the message loop. Silent unless there is news; <paramref name="announce"/> is the
    /// menu's "check now", which wants an answer either way.
    /// </summary>
    private void StartUpdateCheck(bool announce)
    {
        var endpoint = Settings.UpdateUrl;
        if (announce) Say("Checking www.mhsw.net for a newer version...", false);
        Task.Run(async () =>
        {
            var result = await UpdateCheck.Run(endpoint).ConfigureAwait(false);
            if (IsDisposed) return;
            try { BeginInvoke(new Action(() => ShowUpdate(result, announce))); }
            catch (InvalidOperationException) { /* the window went away meanwhile */ }
        });
    }

    private void ShowUpdate(UpdateCheck.Result? result, bool announce)
    {
        if (IsDisposed) return;
        if (result == null)
        {
            if (announce) Say("Could not reach www.mhsw.net to check for updates.", true);
            return;
        }
        if (!result.IsNewer)
        {
            if (announce) Say($"MHCommander {UpdateCheck.Current.ToString(3)} is the latest version.", false);
            return;
        }

        _updateUrl = result.Url;
        _versionLabel.Text = VersionText + "   -   " + result.Latest.ToString(3) + " is available, click to download";
        _versionLabel.Cursor = Cursors.Hand;
        Say($"MHCommander {result.Latest.ToString(3)} is available - click the version in the footer to open www.mhsw.net.", false);
    }

    /// <summary>The footer version: a link only once an update is known.</summary>
    private void OpenUpdatePage()
    {
        if (_updateUrl is not { } url) return;
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { Say("Could not open " + url + ": " + ex.Message, true); }
    }

    private const uint RDW_INVALIDATE = 0x0001;
    private const uint RDW_ERASE = 0x0004;
    private const uint RDW_FRAME = 0x0400;
    private const uint RDW_ALLCHILDREN = 0x0080;
    private const uint RDW_UPDATENOW = 0x0100;

    [DllImport("user32.dll")]
    private static extern bool RedrawWindow(IntPtr hWnd, IntPtr rect, IntPtr region, uint flags);

    /// <summary>
    /// Asked once, on the first start: a Start menu entry is what makes the program
    /// findable by name and pinnable to the taskbar, which an exe cannot do by itself.
    /// A shortcut that is already there (a copy on another machine, an earlier version)
    /// needs no question.
    /// </summary>
    private void OfferStartMenu()
    {
        Settings.StartMenuOffered = true;
        SaveOptions();
        if (StartMenu.Check() != StartMenu.State.Missing) return;

        var answer = MessageBox.Show(this,
            "Add MHCommander to the Start menu?\n\n" +
            "You can then start it by typing its name, and pin it to the taskbar from there.\n\n" +
            "You can do this later too - right-click in a panel and choose Add to Start menu.",
            "MHCommander", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (answer == DialogResult.Yes) AddToStartMenu();
    }

    private void AddToStartMenu()
    {
        var before = StartMenu.Check();
        if (!StartMenu.Create(out var error))
        {
            Say($"Could not create the Start menu shortcut: {error}", true);
            return;
        }
        Say(before == StartMenu.State.Missing
            ? "Added to the Start menu. To pin it to the taskbar, right-click its taskbar icon and choose Pin to taskbar."
            : "Start menu shortcut updated to this copy. To pin it, right-click its taskbar icon and choose Pin to taskbar.",
            false);
    }

    /// <summary>
    /// The folder a panel opens on: the one it stood on last time if that is still there,
    /// the nearest one above it if not, and the fallback when nothing was remembered. A
    /// server root cannot be checked without a network round trip, so it is trusted.
    /// </summary>
    private static string StartPath(string? remembered, string fallback)
    {
        if (string.IsNullOrEmpty(remembered)) return fallback;
        try
        {
            if (Portable.IsDevicePath(remembered!)) return Portable.DeviceConnected(remembered!) ? remembered! : fallback;
            if (NetPath.TryGetServerRoot(remembered!, out _) || LongPath.DirectoryExists(remembered!)) return remembered!;
            return NetPath.IsUnc(remembered!) ? fallback : FilePanel.FirstLivingFolder(remembered!);
        }
        catch
        {
            return fallback;   // a remembered path the framework cannot even parse
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // The shell's transfer with a phone and the unpacking of a ZIP run on background
        // threads that die with the process - a file cut in half on the other side.
        if (_shellBusy || _extracting)
        {
            e.Cancel = true;
            Say(_extracting ? "Still unpacking - the window can close once that is done."
                            : "Still working with a device - the window can close once that is done.", true);
            return;
        }

        // A copy or delete in the background would die with the process, halfway through.
        // Asked first; on yes the jobs are stopped and the window closes once they are.
        if (!BackgroundIdle)
        {
            e.Cancel = true;
            if (_closeWhenIdle) return;   // already stopping
            var what = _deletes.Count == 0 ? "A copy is" : _jobs.Count == 0 ? "A delete is" : "A copy and a delete are";
            var answer = MessageBox.Show(this,
                $"{what} still running in the background.\r\n\r\nStop and quit?",
                "MHCommander", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes) return;
            _closeWhenIdle = true;
            foreach (var p in _jobs) p.Cancel();
            foreach (var d in _deletes) d.Cancel();
            Say("Stopping the background work - the window closes once it has.", false);
            return;
        }

        base.OnFormClosing(e);
        if (e.Cancel) return;

        CaptureState();
        SaveOptions();
    }

    /// <summary>Window, panels, history and sorting into <see cref="Settings"/> - at exit and before Switch to admin.</summary>
    private void CaptureState()
    {
        Settings.WindowMaximized = WindowState == FormWindowState.Maximized;
        Settings.WindowBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        // a panel still looking for its start folder keeps the one remembered from last time
        if (_left.CurrentPath.Length > 0) Settings.LeftPath = _left.CurrentPath;
        if (_right.CurrentPath.Length > 0) Settings.RightPath = _right.CurrentPath;
        Settings.LeftRecent.Clear();
        Settings.LeftRecent.AddRange(_left.Recent);
        Settings.RightRecent.Clear();
        Settings.RightRecent.AddRange(_right.Recent);
        Settings.LeftSort = _left.SortKey;
        Settings.LeftAscending = _left.SortAscending;
        Settings.RightSort = _right.SortKey;
        Settings.RightAscending = _right.SortAscending;
    }

    /// <summary>
    /// The toolbar's Switch to admin: the state goes to the ini, an elevated copy starts
    /// from it (same folders, same window), and this one closes. Windows asks through UAC;
    /// a No leaves everything as it was.
    /// </summary>
    private void SwitchToAdmin()
    {
        if (!BackgroundIdle || _shellBusy || _extracting)
        {
            Say("A copy or delete is still running - switch to admin once it is done.", true);
            return;
        }

        CaptureState();
        SaveOptions();
        // the same call as Run as administrator - Windows may want to show its own prompt first
        var exe = Application.ExecutablePath;
        var error = ShellVerbs.RunAsAdmin(Handle, exe, Path.GetDirectoryName(exe), Elevation.RestartedArg);
        if (error == ERROR_CANCELLED) { Say("Staying as you are - the administrator prompt was declined.", false); return; }
        if (error != 0) { Say($"Cannot start as administrator: {error.AsMessage()}", true); return; }
        Close();
    }

    /// <summary>The switches, written out the moment they change - a crash later loses nothing.</summary>
    private void SaveOptions()
    {
        Settings.DarkMode = Theme.Mode == ThemeMode.Dark;
        Settings.ShowHidden = AppOptions.ShowHidden;
        Settings.ParallelCopy = AppOptions.ParallelCopy;
        Settings.Save();
        if (Settings.Note is { } note && !_saidSettingsNote && !IsDisposed)
        {
            _saidSettingsNote = true;
            Say(note, false);
        }
    }

    private bool _saidSettingsNote;

    // ---- layout ---------------------------------------------------------------------

    private Control BuildToolbar()
    {
        // Two cells: buttons on the left, switches on the right. Everything auto-sizes
        // from the font, so it survives a 125 % monitor - fixed pixel widths did not.
        var bar = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Padding = new Padding(8, 4, 8, 4)
        };
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _hosts.Add(bar);

        var buttons = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Anchor = AnchorStyles.Left,      // left aligned, vertically centred in the row
            Margin = Padding.Empty
        };
        _hosts.Add(buttons);

        var actions = new List<(string, Action)>
        {
            ("Refresh", () => _activePanel.Reload()),
            ("Up", () => _activePanel.GoUp()),
            ("Root", () => _activePanel.GoRoot()),
            ("Swap panels", SwapPanels),
            ("Same folder", SameFolder)
        };
        // only while there is somewhere to switch to - the elevated window says so in its title
        if (!Elevation.IsAdmin) actions.Add(("Switch to admin", SwitchToAdmin));

        foreach (var (text, action) in actions)
        {
            var b = new ThemeButton
            {
                Text = text,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Margin = new Padding(0, 0, 5, 0),
                Font = Theme.UiFont,
                TabStop = false
            };
            b.Click += (_, _) => { action(); if (!IsDisposed) _activePanel.FocusList(); };   // Switch to admin closes
            _buttons.Add(b);
            buttons.Controls.Add(b);
        }

        bar.Controls.Add(buttons, 0, 0);
        bar.Controls.Add(BuildSwitches(), 1, 0);
        return bar;
    }

    /// <summary>
    /// The coffee cup, dark mode and hidden files, right aligned in the toolbar and
    /// centred on the same line as the buttons. They flow right to left so the right
    /// edge stays put.
    /// </summary>
    private Control BuildSwitches()
    {
        var strip = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            FlowDirection = FlowDirection.RightToLeft,
            Anchor = AnchorStyles.Right,     // right aligned, vertically centred in the row
            Margin = Padding.Empty
        };
        _hosts.Add(strip);

        _chkHidden.Text = "Show hidden";
        _chkHidden.Checked = AppOptions.ShowHidden;
        _chkHidden.CheckedChanged += (_, _) => AppOptions.ShowHidden = _chkHidden.Checked;

        _chkDark.Text = "Dark mode";
        _chkDark.Checked = Theme.Mode == ThemeMode.Dark;
        _chkDark.CheckedChanged += (_, _) =>
            Theme.Mode = _chkDark.Checked ? ThemeMode.Dark : ThemeMode.Light;

        // added in flow order: the first one ends up furthest right
        _support.ShowCaption = false;   // just the cup - the tooltip and F1 say the rest
        _support.Margin = new Padding(16, 0, 0, 0);
        _support.Anchor = AnchorStyles.None;    // centred on the row, not stuck to its top
        strip.Controls.Add(_support);

        foreach (var check in new[] { _chkDark, _chkHidden })
        {
            check.AutoSize = true;
            check.FlatStyle = FlatStyle.Flat;
            check.Font = Theme.UiFont;
            check.Margin = new Padding(16, 0, 0, 0);
            check.TabStop = false;
            // the cup is the tallest thing in the strip, so the switches are centred
            // against it instead of sitting at the top of the row
            check.Anchor = AnchorStyles.None;
            _checks.Add(check);
            strip.Controls.Add(check);
        }

        return strip;
    }

    private Control BuildPanels()
    {
        var split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            SplitterWidth = 6,
            BackColor = Theme.Plane
        };
        _split = split;
        // a few pixels round each panel for the glow of the active one
        split.Panel1.Padding = new Padding(8, 5, 5, 5);
        split.Panel2.Padding = new Padding(5, 5, 8, 5);
        split.Panel1.Paint += (_, e) => PaintGlow(e.Graphics, _left);
        split.Panel2.Paint += (_, e) => PaintGlow(e.Graphics, _right);

        foreach (var panel in new[] { _left, _right })
        {
            panel.Dock = DockStyle.Fill;
            panel.GotActive += SetActive;
            panel.FileActivated += Open;
            panel.Status += Say;
            panel.PathChanged += p => { if (ReferenceEquals(p, _activePanel)) UpdatePrompt(); };
            panel.FilesDropped += OnFilesDropped;
            panel.MenuRequested += ShowMenu;
            panel.List.TypedToCommandLine += TypeIntoCommandLine;
        }

        split.Panel1.Controls.Add(_left);
        split.Panel2.Controls.Add(_right);

        // The splitter can only be centred once the real width is known, and the minimum
        // sizes have to wait for that too - setting them earlier throws.
        var centred = false;
        split.SizeChanged += (_, _) =>
        {
            if (centred || split.Width < 600) return;
            centred = true;
            var ratio = Settings.SplitterRatio ?? 0.5;
            split.SplitterDistance = Math.Max(260, Math.Min(split.Width - 260, (int)(split.Width * ratio)));
            split.Panel1MinSize = 260;
            split.Panel2MinSize = 260;
        };
        // only a drag counts - a window resize moves the splitter too, but keeps the ratio
        split.SplitterMoved += (_, _) =>
        {
            if (centred && split.Width > 0) Settings.SplitterRatio = (double)split.SplitterDistance / split.Width;
        };
        return split;
    }

    private Control BuildStatus()
    {
        _status.Dock = DockStyle.Fill;
        _status.TextAlign = ContentAlignment.MiddleLeft;
        _status.ForeColor = Theme.Muted;
        _status.Font = Theme.SmallFont;
        _status.AutoEllipsis = true;

        // background copies report on the right; a click brings their window back. The
        // width is set from the text in UpdateJobStatus - AutoSize and Dock together clip it.
        _jobStatus.Dock = DockStyle.Right;
        _jobStatus.AutoSize = false;
        _jobStatus.AutoEllipsis = true;
        _jobStatus.TextAlign = ContentAlignment.MiddleRight;
        _jobStatus.ForeColor = Theme.Accent;
        _jobStatus.Font = Theme.SmallFont;
        _jobStatus.Cursor = Cursors.Hand;
        _jobStatus.Visible = false;
        _jobStatus.Click += (_, _) => ShowBackgroundJob();
        _jobTick.Tick += (_, _) => UpdateJobStatus();
        _refreshTick.Tick += (_, _) => RefreshRunningCopies();
        _lateRefresh.Tick += (_, _) => RefreshLateTargets();
        _netRefresh.Tick += (_, _) => RefreshNetTargets();

        // and a bar next to the text, so a copy in the background shows at a glance
        _jobBar.Dock = DockStyle.Fill;
        _jobBar.Maximum = 100;
        _jobBar.BarHeight = 8;
        _jobBar.Cursor = Cursors.Hand;
        _jobBar.Click += (_, _) => ShowBackgroundJob();
        _jobBarHost.Dock = DockStyle.Right;
        _jobBarHost.Width = 180;                          // scaled with the form (AutoScaleMode.Dpi)
        _jobBarHost.Padding = new Padding(10, 0, 0, 0);   // air between the text and the bar
        _jobBarHost.Visible = false;
        _jobBarHost.Controls.Add(_jobBar);
        _hosts.Add(_jobBarHost);

        // "done" notices get a label of their own: their colour (red on trouble) must not
        // spill over the progress of the jobs still running next to them
        _notice.Dock = DockStyle.Right;
        _notice.AutoSize = false;
        _notice.AutoEllipsis = true;
        _notice.TextAlign = ContentAlignment.MiddleRight;
        _notice.Font = Theme.SmallFont;
        _notice.Visible = false;

        var host = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10, 0, 10, 0) };
        _hosts.Add(host);
        host.Controls.Add(_status);
        host.Controls.Add(_notice);
        host.Controls.Add(_jobStatus);
        host.Controls.Add(_jobBarHost);   // added last, docked first: the bar sits at the far right
        return host;
    }

    private Control BuildFunctionKeys()
    {
        var bar = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 9, RowCount = 1, Padding = new Padding(8, 1, 8, 1) };
        _hosts.Add(bar);
        for (var i = 0; i < 9; i++) bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / 9f));
        bar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));   // the keys fill the row, never stick out of it

        var keys = new (string label, Action action)[]
        {
            ("F1 Help", ShowHelp),
            ("F3 View", View),
            ("F4 Edit", EditFile),
            ("F5 Copy", () => Transfer(false)),
            ("F6 Move", () => Transfer(true)),
            ("F7 Folder", NewFolder),   // short, so it fits a narrow window too
            ("F8 Delete", () => DeleteSelected(false)),
            ("F9 Refresh", () => _activePanel.Reload()),
            ("F10 Exit", Close)
        };

        var column = 0;
        foreach (var (label, action) in keys)
        {
            var b = new ThemeButton
            {
                Text = label,
                KeyCap = true,   // "F5" in the accent, "Copy" in the ink
                Dock = DockStyle.Fill,
                Margin = new Padding(2, 0, 2, 0),
                Font = Theme.UiFont,
                TabStop = false
            };
            b.Click += (_, _) => { action(); if (!IsDisposed && !_activePanel.PathEditing) _activePanel.FocusList(); };
            _buttons.Add(b);
            bar.Controls.Add(b, column++, 0);
        }
        return bar;
    }

    /// <summary>
    /// The footer every MHSW.NET app carries: version on the left, signature on the
    /// right. The row is 30 px with 8 px bottom padding - anything less clips the text.
    /// </summary>
    private Control BuildFooter()
    {
        var p = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8, 0, 8, 8) };
        _hosts.Add(p);

        // the signature doubles as the link to the site
        var signature = new LinkLabel
        {
            Text = Copyright,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleRight,
            Font = Theme.SmallFont,
            // the footer grey, underlined only under the pointer, so the line reads
            // exactly as it did before until someone goes for it
            ForeColor = Theme.FooterText,
            LinkColor = Theme.FooterText,
            ActiveLinkColor = Theme.FooterText,
            VisitedLinkColor = Theme.FooterText,
            LinkBehavior = LinkBehavior.HoverUnderline,
            LinkArea = SignatureLinkArea
        };
        signature.LinkClicked += (_, _) => OpenWebsite();

        var version = _versionLabel;
        version.Text = VersionText;
        version.Dock = DockStyle.Left;
        version.AutoSize = true;          // grows when "1.1.3 is available" is added behind it
        version.TextAlign = ContentAlignment.MiddleLeft;
        version.ForeColor = Theme.FooterText;
        version.Font = Theme.SmallFont;
        version.Click += (_, _) => OpenUpdatePage();

        // the Fill label goes in first so the docked one is laid out before it
        p.Controls.Add(signature);
        p.Controls.Add(version);
        _footerLabels.Add(signature);
        _footerLabels.Add(version);
        return p;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Chrome.Apply(this);
        if (!_revealed) Chrome.Cloak(this, true);   // see RevealWhenReady
    }

    /// <summary>Repaints the whole window in the current theme. Called on every mode switch.</summary>
    private void ApplyTheme()
    {
        Chrome.Apply(this);
        BackColor = Theme.Plane;
        foreach (var host in _hosts) host.BackColor = Theme.Plane;

        if (_split != null)
        {
            _split.BackColor = Theme.Plane;
            _split.Panel1.BackColor = Theme.Plane;
            _split.Panel2.BackColor = Theme.Plane;
        }

        // ThemeButton reads its colours while it paints - a repaint is all a switch needs
        foreach (var b in _buttons) b.Invalidate();

        foreach (var c in _checks)
        {
            c.BackColor = Theme.Plane;
            c.ForeColor = Theme.Ink;
        }

        // the cup reads the theme while it paints, so a repaint is all it needs
        _support.Invalidate();
        _shell.Invalidate();

        foreach (var l in _footerLabels)
        {
            l.ForeColor = Theme.FooterText;
            // the signature is a LinkLabel - its text is painted in the link colours,
            // not in ForeColor, so those have to follow the theme as well
            if (l is LinkLabel link)
                link.LinkColor = link.ActiveLinkColor = link.VisitedLinkColor = Theme.FooterText;
        }
        _status.ForeColor = _statusIsError ? Theme.Alarm : Theme.Muted;
        _jobStatus.ForeColor = Theme.Accent;
        _notice.ForeColor = _noticeError ? Theme.Alarm : Theme.Accent;

        _cmdPrompt.ForeColor = Theme.Muted;
        _cmdPrompt.BackColor = Theme.Plane;
        _cmdLine.BackColor = Theme.Surface;
        _cmdLine.ForeColor = Theme.SurfaceText;
        _menu.BackColor = Theme.ButtonFace;   // the renderer reads the rest at paint time

        _left.ApplyTheme();
        _right.ApplyTheme();
    }

    private void ReloadBothPanels() => ReloadPanels();

    /// <summary>
    /// Reads the disk panels again (quiet - the result of the operation that asked for this
    /// stays in the status line). A panel on a phone is read again only when its folder is
    /// among the touched ones: a read there takes a minute, and an operation elsewhere - a
    /// copy off the phone, a delete on the disk - changes nothing in it. What an operation
    /// changes on the phone goes into the panel by hand (AddEntries, RemoveEntries).
    /// </summary>
    private void ReloadPanels(params string?[] touched)
    {
        foreach (var panel in new[] { _left, _right })
        {
            if (Portable.IsDevicePath(panel.CurrentPath) &&
                !touched.Any(t => t != null && IsSameFolder(panel.CurrentPath, t))) continue;
            panel.Reload(quiet: true);
        }
    }

    /// <summary>The row a copy or move puts into the destination folder on the phone, as far as the panel can tell.</summary>
    private static FsEntry Arrived(FsEntry source, string folder, string? newName)
    {
        var name = newName ?? source.DisplayName;
        var (namePart, extPart) = source.IsDir ? (name, string.Empty) : FsEntry.Split(name);
        return new FsEntry
        {
            DisplayName = name,
            FullPath = Portable.Combine(folder, name),
            NamePart = namePart,
            ExtPart = extPart,
            IsDir = source.IsDir,
            Size = source.Size,
            Modified = source.Modified == default ? DateTime.Now : source.Modified
        };
    }

    // ---- commands -------------------------------------------------------------------

    private FilePanel Other => ReferenceEquals(_activePanel, _left) ? _right : _left;

    private void SetActive(FilePanel panel)
    {
        _activePanel = panel;
        _left.Active = ReferenceEquals(panel, _left);
        _right.Active = ReferenceEquals(panel, _right);
        UpdatePrompt();
        _split?.Panel1.Invalidate();
        _split?.Panel2.Invalidate();
    }

    /// <summary>
    /// A soft accent glow round the active panel: a few rings fading outwards, painted on
    /// the split's own panels in the room their padding leaves. Tells at a glance where the
    /// keys go, more than the colour of the path bar alone.
    /// </summary>
    private void PaintGlow(Graphics g, FilePanel panel)
    {
        if (!panel.Active) return;
        var r = panel.Bounds;
        var steps = LogicalToDeviceUnits(5);
        for (var i = 1; i <= steps; i++)
        {
            var alpha = (int)(110 * Math.Pow(1 - (i - 1) / (double)steps, 2));
            using var pen = new Pen(Color.FromArgb(alpha, Theme.Accent));
            g.DrawRectangle(pen, r.X - i, r.Y - i, r.Width + 2 * i - 1, r.Height + 2 * i - 1);
        }
    }

    private void SwitchPanel()
    {
        var other = Other;
        SetActive(other);
        other.FocusList();
    }

    private void SwapPanels()
    {
        var l = _left.CurrentPath;
        var r = _right.CurrentPath;
        if (string.Equals(l, r, StringComparison.OrdinalIgnoreCase))
        {
            // nothing would change on screen, and silence looks like a broken button
            Say("Both panels already show the same folder - nothing to swap.", false);
            return;
        }
        _left.Navigate(r);
        _right.Navigate(l);
    }

    private void SameFolder()
    {
        if (string.Equals(Other.CurrentPath, _activePanel.CurrentPath, StringComparison.OrdinalIgnoreCase))
        {
            Say("The other panel already shows this folder.", false);
            return;
        }
        Other.Navigate(_activePanel.CurrentPath);
    }

    /// <summary>
    /// Shift+F2 - marks in each panel what the other one lacks: files and folders that are
    /// not there, and files that are newer, or the same age and bigger (an interrupted copy
    /// leaves the smaller one behind). Against a phone only the size counts - it dates a
    /// copied file by the copy. An empty file is never offered over one with data. Works on
    /// what the panels already hold, so a phone is not read again. Folders on both sides
    /// are not looked into.
    /// </summary>
    private void CompareFolders()
    {
        if (_left.Reading || _right.Reading) { Say("A panel is still being read - compare once it is done.", true); return; }
        if (string.Equals(_left.CurrentPath, _right.CurrentPath, StringComparison.OrdinalIgnoreCase))
        {
            Say("Both panels show the same folder - nothing to compare.", false);
            return;
        }

        var left = Index(_left.AllEntries);
        var right = Index(_right.AllEntries);
        // a phone stamps a copied file with the time of the copy, not the file's own date,
        // so against a device the dates say nothing and only the size counts
        var bySize = Portable.IsDevicePath(_left.CurrentPath) || Portable.IsDevicePath(_right.CurrentPath);
        var (leftMarked, leftBytes) = MarkDifferences(_left, right, bySize);
        var (rightMarked, rightBytes) = MarkDifferences(_right, left, bySize);

        if (leftMarked == 0 && rightMarked == 0) { Say("Both folders hold the same files.", false); return; }
        var active = _activePanel == _left ? (leftMarked, leftBytes) : (rightMarked, rightBytes);
        var other = _activePanel == _left ? rightMarked : leftMarked;
        Say(active.Item1 == 0
            ? $"Nothing here is missing in the other panel; {other:N0} marked there."
            : $"{active.Item1:N0} marked here ({Format.Bytes(active.Item2)}) - missing or newer in the other panel; {other:N0} marked there. F5 copies them.", false);

        static Dictionary<string, FsEntry> Index(IReadOnlyList<FsEntry> entries)
        {
            var map = new Dictionary<string, FsEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in entries)
                if (!e.IsParent && !map.ContainsKey(e.DisplayName)) map[e.DisplayName] = e;
            return map;
        }
    }

    /// <summary>Marks the rows of <paramref name="panel"/> that <paramref name="other"/> lacks; returns how many and their bytes.</summary>
    private static (int Count, long Bytes) MarkDifferences(FilePanel panel, Dictionary<string, FsEntry> other, bool bySize)
    {
        var count = 0;
        long bytes = 0;
        foreach (var e in panel.List.Entries) e.Marked = false;   // the old marks would mix in
        panel.List.Mark(e =>
        {
            var wanted = Wanted(e, other.TryGetValue(e.DisplayName, out var o) ? o : null);
            if (wanted) { count++; bytes += e.Shown; }
            return wanted;
        }, true);
        return (count, bytes);

        bool Wanted(FsEntry mine, FsEntry? theirs)
        {
            if (theirs == null) return true;
            if (mine.IsDir || theirs.IsDir) return false;   // a folder on both sides is not looked into
            // an empty file is what a failed copy leaves - never offer it over one with data
            if (mine.Size == 0 && theirs.Size > 0) return false;
            // the bigger one is the complete one; the same size is taken for the same file
            if (bySize) return mine.Size > theirs.Size;

            var seconds = (mine.Modified - theirs.Modified).TotalSeconds;
            // FAT keeps time to 2 s; a phone or a FAT card may be off by whole hours (time zone, DST)
            var hours = Math.Round(seconds / 3600);
            var shifted = hours != 0 && Math.Abs(hours) <= 14 && Math.Abs(seconds - hours * 3600) <= 2;
            var newer = seconds > 2 && !shifted;
            var sameTime = Math.Abs(seconds) <= 2 || shifted;
            return newer || mine.Size != theirs.Size && sameTime && mine.Size > theirs.Size;
        }
    }

    private bool _statusIsError;

    private void Say(string message, bool isError)
    {
        _status.Text = message;
        _statusIsError = isError;
        _status.ForeColor = isError ? Theme.Alarm : Theme.Muted;
    }

    /// <summary>An exception nothing else caught (see Program.Main) - said, not a crash dialog.</summary>
    internal void ReportError(Exception ex) => Say($"Something went wrong: {ex.Message}", true);

    private void NotYet(string what) => Say($"{what} is not implemented yet.", false);

    /// <summary>F1 - the shortcut list. Opened fresh, so it picks up the current theme.</summary>
    private void ShowHelp()
    {
        using var help = new HelpForm();
        help.ShowDialog(this);
        _activePanel.FocusList();
    }

    /// <summary>
    /// True, said in the status line, when the active panel is on a phone or camera and
    /// <paramref name="what"/> only works with files on a disk.
    /// </summary>
    private bool OnDevice(string what)
    {
        if (!Portable.IsDevicePath(_activePanel.CurrentPath)) return false;
        Say($"{what} is not available on a phone or camera - copy it to a disk first (F5).", true);
        return true;
    }

    /// <summary>A copy, delete or new folder on a device is running - one at a time.</summary>
    private bool _shellBusy;

    private void Open(FsEntry entry)
    {
        if (entry.InArchive)
        {
            FetchFromArchive(entry, copy => OpenFile(copy, entry.DisplayName));
            return;
        }
        if (Portable.IsDevicePath(entry.FullPath))
        {
            FetchFromDevice(entry, copy => OpenFile(copy, entry.DisplayName));
            return;
        }
        OpenFile(entry.FullPath, entry.DisplayName);
    }

    private void OpenFile(string path, string name)
    {
        try
        {
            // in its own folder, as Explorer starts it - a batch file with relative paths
            // would otherwise work in whatever folder MHCommander itself was started from
            var home = Path.GetDirectoryName(path);
            var info = new ProcessStartInfo(path) { UseShellExecute = true };
            if (!string.IsNullOrEmpty(home) && !NetPath.IsUnc(home!)) info.WorkingDirectory = home!;
            Process.Start(info);
            Say($"Opened {name}", false);
        }
        catch (Exception ex)
        {
            Say($"Cannot open {name}: {ex.Message}", true);
        }
    }

    /// <summary>
    /// The item under the cursor started elevated - the shell's "runas" verb, so Windows
    /// shows its own UAC prompt. The working folder is the one the file sits in, as with a
    /// double-click in Explorer.
    /// </summary>
    private void RunAsAdmin()
    {
        var entry = _activePanel.List.Current;
        if (entry == null || entry.IsParent) return;
        if (entry.IsDir) { Say("Run as administrator starts a program or a script, not a folder.", true); return; }
        if (entry.InArchive || Portable.IsDevicePath(entry.FullPath))
        {
            Say("Copy it to a disk first (F5) - Windows can only start it as administrator from there.", true);
            return;
        }

        // ShellExecuteEx as Explorer calls it, not Process.Start - see ShellVerbs.RunAsAdmin
        var error = ShellVerbs.RunAsAdmin(Handle, entry.FullPath, Path.GetDirectoryName(entry.FullPath));
        if (error == 0) Say($"Started {entry.DisplayName} as administrator", false);
        else if (error == ERROR_CANCELLED) Say($"{entry.DisplayName} was not started - the administrator prompt was declined.", false);
        else Say($"Cannot run {entry.DisplayName} as administrator: {error.AsMessage()}", true);
    }

    /// <summary>No in the UAC prompt.</summary>
    private const int ERROR_CANCELLED = 1223;

    // static fields are set in the order they are written - these two come first
    private static readonly string CacheRoot = Path.Combine(Path.GetTempPath(), "MHCommander");

    /// <summary>
    /// This process's own folder for fetched and unpacked copies. One per process: with a
    /// shared folder, closing one window wiped the files another window's editor had open.
    /// </summary>
    private static readonly string SessionCache = Path.Combine(CacheRoot,
        Process.GetCurrentProcess().Id.ToString(System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>
    /// Where files fetched from a phone or camera go - Enter, F3 and F4 work on the copy,
    /// since nothing but the shell can read the device. Each file gets a folder of its own
    /// (the same name comes up in many folders of a phone); the lot goes at exit.
    /// </summary>
    private static readonly string DeviceCache = Path.Combine(SessionCache, "device");

    /// <summary>
    /// Copies a file off the device with the shell (its progress dialog shows for a big
    /// video, Cancel there is honoured) and hands the copy to <paramref name="then"/>.
    /// </summary>
    private void FetchFromDevice(FsEntry entry, Action<string> then)
    {
        if (entry.IsDir) return;
        if (_shellBusy) { Say("Something is still running on a device - wait for it to finish.", true); return; }
        var owner = Handle;
        var folder = Path.Combine(DeviceCache, Path.GetRandomFileName());
        var copy = Path.Combine(folder, entry.DisplayName);
        _shellBusy = true;
        Say($"Fetching {entry.DisplayName} from {Portable.DeviceName(entry.FullPath)}...", false);
        OffUi(() =>
        {
            Directory.CreateDirectory(folder);
            var item = entry.ShellPath ?? Portable.ResolveItem(entry.FullPath)
                       ?? throw new IOException($"{entry.DisplayName} is not on the device any more");
            var outcome = Portable.Transfer(owner, new[] { item }, folder, null, move: false);
            if (outcome.Error != null) throw new IOException(outcome.Error);
            if (outcome.Aborted) return null;
            if (!File.Exists(copy)) throw new IOException("the device did not hand it over");
            return copy;
        }, (file, error) =>
        {
            _shellBusy = false;
            if (error != null) { Say($"Cannot fetch {entry.DisplayName}: {error.Message}", true); return; }
            if (file == null) { Say($"Fetching {entry.DisplayName} was cancelled.", false); return; }
            then(file);
        });
    }

    /// <summary>The fetched copies go with the session; one still open elsewhere is left to Windows.</summary>
    private static void DropDeviceCache()
    {
        Drop(SessionCache);
        // what a crashed or killed session left behind: folders named after a process id
        // that no running process has any more
        try
        {
            foreach (var dir in Directory.GetDirectories(CacheRoot))
            {
                if (!int.TryParse(Path.GetFileName(dir), System.Globalization.NumberStyles.None,
                        System.Globalization.CultureInfo.InvariantCulture, out var id)) continue;
                try { using var alive = Process.GetProcessById(id); continue; }
                catch (ArgumentException) { /* no such process - the folder is nobody's */ }
                catch (InvalidOperationException) { continue; }
                Drop(dir);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* next time */ }

        void Drop(string cache)
        {
            try { if (Directory.Exists(cache)) Directory.Delete(cache, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* next time */ }
        }
    }

    /// <summary>Where Enter, F3 and F4 unpack a file from a ZIP opened in a panel - gone at exit, like <see cref="DeviceCache"/>.</summary>
    private static readonly string ArchiveCache = Path.Combine(SessionCache, "zip");

    /// <summary>Unpacks one file of an archive into a folder of its own and hands the copy to <paramref name="then"/>.</summary>
    private void FetchFromArchive(FsEntry entry, Action<string> then)
    {
        if (entry.IsDir) return;
        var folder = Path.Combine(ArchiveCache, Path.GetRandomFileName());
        Say($"Unpacking {entry.DisplayName}...", false);
        OffUi(() =>
        {
            var (files, _) = ZipFolder.Plan(new[] { entry.FullPath }, folder);
            if (files.Count == 0) throw new IOException("it is not in the archive any more");
            ZipFolder.TrySplit(entry.FullPath, out var archive, out _);
            ZipFolder.Extract(archive, files, new List<string> { folder }, _ => { }, () => false);
            return files[0].Target;
        }, (copy, error) =>
        {
            if (error != null || copy == null) { Say($"Cannot unpack {entry.DisplayName}: {error?.Message}", true); return; }
            Say(string.Empty, false);
            then(copy);
        });
    }

    /// <summary>
    /// True, said in the status line, when the active panel shows the inside of a ZIP and
    /// <paramref name="what"/> would have to change it or needs a real file.
    /// </summary>
    private bool InArchive(string what)
    {
        if (!_activePanel.InArchive) return false;
        Say($"{what} is not available inside a ZIP archive - it is read only here. F5 copies files out.", true);
        return true;
    }

    /// <summary>
    /// F5 out of a ZIP opened in the panel: the marked items unpacked into
    /// <paramref name="target"/> on a worker thread, the progress in the status line.
    /// Files already there are asked about once for all of them.
    /// </summary>
    private void ExtractTransfer(List<FsEntry> sources, string target)
    {
        if (_extracting) { Say("Still unpacking - wait for it to finish.", true); return; }
        if (!ZipFolder.TrySplit(sources[0].FullPath, out var archive, out _)) return;
        var paths = sources.Select(s => s.FullPath).ToList();

        OffUi(() =>
        {
            var plan = ZipFolder.Plan(paths, target);
            var clashes = plan.Files.Count(f => LongPath.FileExists(f.Target));
            return (plan, clashes);
        }, (planned, error) =>
        {
            if (error != null) { Say($"Cannot read {Path.GetFileName(archive)}: {error.Message}", true); return; }
            var (plan, clashes) = planned;
            var files = plan.Files;
            if (clashes > 0)
            {
                var answer = MessageBox.Show(this,
                    $"{clashes} of the files are already in {target}.\n\nYes - overwrite them\nNo - skip them, unpack the rest",
                    "Unpack from ZIP", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button3);
                if (answer == DialogResult.Cancel) return;
                if (answer == DialogResult.No) files = files.Where(f => !LongPath.FileExists(f.Target)).ToList();
            }

            var total = Math.Max(1, files.Sum(f => f.Size));
            var name = Path.GetFileName(archive);
            var last = 0L;
            _extracting = true;
            Say($"Unpacking from {name}...", false);
            OffUi(() =>
            {
                ZipFolder.Extract(archive, files, plan.Folders, done =>
                {
                    // the status line at most every 200 ms - a call per buffer would flood the UI thread
                    var now = Environment.TickCount;
                    if (now - Interlocked.Read(ref last) < 200) return;
                    Interlocked.Exchange(ref last, now);
                    try { BeginInvoke(new Action(() => Say($"Unpacking from {name}... {done * 100 / total} %", false))); }
                    catch (InvalidOperationException) { /* the window is closing */ }
                }, () => IsDisposed);
                return files.Count;
            }, (count, failure) =>
            {
                _extracting = false;
                foreach (var p in new[] { _left, _right })
                    if (IsSameFolder(p.CurrentPath, target)) p.Reload(quiet: true);
                if (failure != null) { Say($"Unpacking from {name} failed: {failure.Message}", true); return; }
                Say($"Unpacked {count} file(s) from {name} to {target}.", false);
            });
        });
    }

    private bool _extracting;

    /// <summary>
    /// Ctrl+M - the marked items (or the one under the cursor) renamed by a pattern. The
    /// dialog shows the new names as they are typed; the renaming runs off this thread.
    /// </summary>
    private void MultiRenameSelected()
    {
        if (OnDevice("Multi-rename") || InArchive("Multi-rename")) return;
        var panel = _activePanel;
        var folder = panel.CurrentPath;
        if (NetPath.TryGetServerRoot(folder, out _)) { Say("A server root is not a folder - open a share first.", true); return; }
        var items = panel.List.Target().Where(e => !e.IsParent).ToList();
        if (items.Count == 0) { Say("Nothing to rename - mark files with Space or Insert first.", false); return; }

        List<MultiRename.Planned> plan;
        using (var dialog = new MultiRenameForm(items, panel.AllEntries.Where(e => !e.IsParent).Select(e => e.DisplayName)))
        {
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            plan = dialog.Plan;
        }

        var cursor = panel.List.Current;
        var landOn = plan.FirstOrDefault(p => cursor != null && p.Entry == cursor)?.NewName ?? cursor?.DisplayName;
        Say($"Renaming {plan.Count(p => p.Changes)} item(s)...", false);
        OffUi(() => MultiRename.Run(folder, plan), (outcome, error) =>
        {
            if (string.Equals(panel.CurrentPath, folder, StringComparison.OrdinalIgnoreCase)) panel.Navigate(folder, landOn, 0, quiet: true);
            if (error != null) { Say($"Multi-rename failed: {error.Message}", true); return; }
            if (outcome.Error != null) { Say($"Renamed {outcome.Done}, then stopped - {outcome.Error}", true); return; }
            Say($"Renamed {outcome.Done} item(s).", false);
        });
    }

    /// <summary>Shift+F6 - the name editor in the list, but not inside a ZIP.</summary>
    private void Rename()
    {
        if (InArchive("Rename")) return;
        _activePanel.List.BeginRename();
    }

    /// <summary>
    /// Alt+F7 - the search window, starting in the active folder. "Go to file" there lands
    /// the panel on the hit: its folder is opened and the cursor put on the name.
    /// </summary>
    private void FindFiles()
    {
        if (OnDevice("Find files") || InArchive("Find files")) return;
        using var search = new SearchForm(_activePanel.CurrentPath);
        if (search.ShowDialog(this) == DialogResult.OK && search.Picked is { } picked)
        {
            var folder = Path.GetDirectoryName(picked);
            if (folder != null) _activePanel.Navigate(folder, Path.GetFileName(picked));
        }
        _activePanel.FocusList();
    }

    private void View()
    {
        var entry = _activePanel.List.Current;
        if (entry is null or { IsDir: true }) { Say("Nothing to view.", false); return; }
        if (entry.InArchive) { FetchFromArchive(entry, ViewFile); return; }
        if (Portable.IsDevicePath(entry.FullPath))
        {
            FetchFromDevice(entry, copy => ViewFile(copy));
            return;
        }
        if (!ImageView.IsPictureName(entry.FullPath)) { ViewFile(entry.FullPath); return; }

        // a picture: the arrows in the viewer step through the pictures of the panel, in its
        // order, and the cursor follows to the one the viewer was closed on
        var panel = _activePanel;
        var pictures = panel.List.Entries
            .Where(e => !e.IsDir && !e.InArchive && e.ShellPath == null && ImageView.IsPictureName(e.FullPath))
            .Select(e => e.FullPath)
            .ToList();
        using var viewer = new ViewerForm(entry.FullPath, pictures);
        viewer.ShowDialog(this);
        if (string.Equals(viewer.CurrentPath, entry.FullPath, StringComparison.OrdinalIgnoreCase)) return;
        var list = panel.List.Entries;
        for (var i = 0; i < list.Count; i++)
            if (string.Equals(list[i].FullPath, viewer.CurrentPath, StringComparison.OrdinalIgnoreCase)) { panel.List.SetCursor(i); break; }
    }

    private void ViewFile(string path)
    {
        using var viewer = new ViewerForm(path);
        viewer.ShowDialog(this);
    }

    private void EditFile()
    {
        var entry = _activePanel.List.Current;
        if (entry is null or { IsDir: true }) { Say("Nothing to edit.", false); return; }
        if (entry.InArchive)
        {
            // the editor gets an unpacked copy - what it saves does not go back into the archive
            FetchFromArchive(entry, copy => Edit(copy, "A copy unpacked from the ZIP - changes stay outside it. "));
            return;
        }
        if (Portable.IsDevicePath(entry.FullPath))
        {
            // the editor gets a copy - what it saves stays on the disk, not on the phone
            FetchFromDevice(entry, copy => Edit(copy, "A copy from the device - "));
            return;
        }
        Edit(entry.FullPath, string.Empty);
    }

    /// <summary>Opens a file in its editor - the first rule whose mask fits, Editor= (Notepad) for the rest.</summary>
    private void Edit(string path, string sayFirst)
    {
        var name = Path.GetFileName(path);
        var (program, arguments) = Editors.For(path);
        try
        {
            Process.Start(new ProcessStartInfo(program, arguments)
            {
                UseShellExecute = true,
                // a bare name not found anywhere would be looked for in the working directory
                // first - not the folder of a file that may have come from anywhere
                WorkingDirectory = Path.IsPathRooted(program) ? Path.GetDirectoryName(path) ?? string.Empty : string.Empty
            });
            Say($"{sayFirst}Editing {name} in {Editors.ShortName(program)}.", false);
        }
        catch (Exception ex)
        {
            Say($"Cannot start {program}: {ex.Message} - right-click, Editors for F4 sets another.", true);
        }
    }

    /// <summary>
    /// Shift+F4 - a new file, straight into its editor. A name that is already there is
    /// simply opened, the way Total Commander does it; nothing is overwritten.
    /// </summary>
    private void NewFile()
    {
        var folder = _activePanel.CurrentPath;
        if (NetPath.TryGetServerRoot(folder, out _)) { Say("A server root is not a folder - open a share first.", true); return; }
        if (OnDevice("Shift+F4 New file") || InArchive("Shift+F4 New file")) return;

        string name;
        using (var dialog = new InputDialog("New file", "Name of the new file - it opens in its editor:", "new.txt"))
        {
            if (dialog.ShowDialog(this) != DialogResult.OK || dialog.Value.Length == 0) return;
            name = dialog.Value;
        }
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            Say($"\"{name}\" is not a valid file name.", true);
            return;
        }

        var path = Path.Combine(folder, name);
        var panel = _activePanel;
        OffUi(() =>
        {
            if (LongPath.FileExists(path)) return false;
            using (new FileStream(LongPath.Prefix(path), FileMode.CreateNew, FileAccess.Write)) { }
            return true;
        }, (created, error) =>
        {
            if (error != null) { Say($"Cannot create {name}: {error.Message}", true); return; }

            // the new file shows, with the cursor on it - quietly, or the read coming back
            // after the editor started would wipe what the status line says about it
            if (string.Equals(panel.CurrentPath, folder, StringComparison.OrdinalIgnoreCase))
                panel.Navigate(folder, name, 0, quiet: true);
            Edit(path, created ? $"Created {name}. " : $"{name} was there already. ");
        });
    }

    // ---- recent folders (Alt+Down) -------------------------------------------------------

    private readonly ContextMenuStrip _recentMenu = new();

    /// <summary>
    /// The folders the active panel was in last, newest first, under its path bar - 1-9
    /// jump. The one the panel is in now is left out; picking one is a normal step, so
    /// Alt+Left leads back from it.
    /// </summary>
    private void ShowRecent()
    {
        if (_recentMenu.Renderer is not ThemeRenderer) _recentMenu.Renderer = new ThemeRenderer();
        _recentMenu.Font = Theme.UiFont;
        _recentMenu.ShowImageMargin = false;
        _recentMenu.Items.Clear();

        var panel = _activePanel;
        var folders = panel.Recent
            .Where(f => !string.Equals(f.TrimEnd('\\'), panel.CurrentPath.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            .ToList();
        for (var i = 0; i < folders.Count; i++)
        {
            var folder = folders[i];
            var caption = ShortenPath(folder).Replace("&", "&&");
            var item = new ToolStripMenuItem(i < 9 ? $"&{i + 1}   {caption}" : $"     {caption}");
            item.Click += (_, _) => { panel.Navigate(folder); panel.FocusList(); };
            _recentMenu.Items.Add(item);
        }
        if (folders.Count == 0)
            _recentMenu.Items.Add(new ToolStripMenuItem("No other folders visited yet") { Enabled = false });

        _recentMenu.Show(panel.MenuAnchor);
    }

    /// <summary>Right-click → Editors for F4: the default editor and the rules per file type.</summary>
    private void EditEditors()
    {
        // the file under the cursor: the dialog says what F4 does with it and offers its type
        var current = _activePanel.List.Current is { IsDir: false, IsParent: false } file ? file.FullPath : null;
        using var dialog = new EditorsForm(Settings.Editor, Settings.EditorRules, current);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        Settings.Editor = dialog.DefaultEditor.Length > 0 ? dialog.DefaultEditor : "notepad.exe";
        Settings.EditorRules.Clear();
        Settings.EditorRules.AddRange(dialog.Rules);
        SaveOptions();
        Say(Settings.EditorRules.Count == 0
            ? $"F4 opens everything in {Editors.ShortName(Settings.Editor)}."
            : $"F4 editors saved - {Settings.EditorRules.Count} rule(s), the rest in {Editors.ShortName(Settings.Editor)}.", false);
    }

    /// <summary>Alt+Enter - the shell's own Properties sheet.</summary>
    private void Properties()
    {
        if (OnDevice("Properties") || InArchive("Properties")) return;
        var entry = _activePanel.List.Current;
        var path = entry is { IsParent: false } ? entry.FullPath : _activePanel.CurrentPath;
        if (!ShellVerbs.ShowProperties(Handle, path, out var error))
            Say($"Cannot show properties: {error}", true);
    }

    /// <summary>
    /// The tile at the end of the command line: PowerShell as administrator, in the active
    /// panel's folder. An elevated process starts in System32 whatever directory it is
    /// handed, so the folder goes in as a command. Where the panel shows no real folder
    /// (a server, a phone, the inside of a ZIP) the console opens where Windows puts it.
    /// </summary>
    private void OpenAdminShell()
    {
        var folder = _activePanel.CurrentPath;
        var real = folder.Length > 0 && !NetPath.TryGetServerRoot(folder, out _)
                   && !Portable.IsDevicePath(folder) && !ZipFolder.IsInside(folder);
        // single quotes take the path literally; one inside it is doubled
        var arguments = real ? "-NoExit -Command \"Set-Location -LiteralPath '" + folder.Replace("'", "''") + "'\"" : "-NoExit";
        var error = ShellVerbs.RunAsAdmin(Handle, "powershell.exe", null, arguments);
        if (error == ERROR_CANCELLED) Say("The administrator prompt was declined - no PowerShell opened.", false);
        else if (error != 0) Say($"Cannot open PowerShell as administrator: {error.AsMessage()}", true);
        else Say(real ? $"PowerShell (administrator) opened in {folder}" : "PowerShell (administrator) opened.", false);
        _activePanel.FocusList();
    }

    /// <summary>Ctrl+T - a console in the folder the active panel shows. Windows Terminal when it is there.</summary>
    private void OpenTerminal()
    {
        var folder = _activePanel.CurrentPath;
        if (NetPath.TryGetServerRoot(folder, out _)) { Say("A server has no folder to open a console in.", false); return; }
        if (Portable.IsDevicePath(folder)) { Say("A phone or camera has no folder to open a console in.", false); return; }
        if (InArchive("A console")) return;
        try
        {
            var wt = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                @"Microsoft\WindowsApps\wt.exe");
            var info = File.Exists(wt)
                // C:\ would end the argument in \" - an escaped quote to the terminal's parser
                ? new ProcessStartInfo(wt, $"-d \"{(folder.EndsWith("\\", StringComparison.Ordinal) ? folder + "." : folder)}\"")
                : new ProcessStartInfo("powershell.exe") { WorkingDirectory = folder };
            info.UseShellExecute = true;
            Process.Start(info);
        }
        catch (Exception ex)
        {
            Say($"Cannot open a console: {ex.Message}", true);
        }
    }

    /// <summary>
    /// F8 / Del. Goes to the recycle bin unless <paramref name="permanent"/> is set
    /// (Shift+Del), and always asks first - this is the one place that must not be quiet.
    /// </summary>
    private void DeleteSelected(bool permanent)
    {
        if (InArchive("Delete")) return;
        var targets = _activePanel.List.Target();
        if (targets.Count == 0) { Say("Nothing to delete.", false); return; }

        var what = targets.Count == 1
            ? $"\"{targets[0].DisplayName}\""
            : $"{targets.Count} items";

        if (Portable.IsDevicePath(_activePanel.CurrentPath)) { DeleteOnDevice(targets, what); return; }
        // the rows of \\server are whole shares - deleting one would empty it
        if (targets.Any(t => NetPath.TryGetServerRoot(Path.GetDirectoryName(t.FullPath) ?? t.FullPath, out _))
            || NetPath.TryGetServerRoot(_activePanel.CurrentPath, out _))
        {
            Say("A share is not a folder - open it and delete what is inside.", true);
            return;
        }

        // Enter answers Cancel, as the MessageBox did; F2 sends the delete to the background
        DeleteDialog.Choice choice;
        // a share or a stick has no recycle bin - the question must say so before Del goes
        // and on a share, F2 is the quick parallel delete - say so where the choice is made
        // where the items really are - the panel's path may already be the target of a
        // step to another folder that has not arrived yet
        var folder = Path.GetDirectoryName(targets[0].FullPath) ?? _activePanel.CurrentPath;
        // no bin there: it is a delete for good whatever key started it, and said so
        var forGood = permanent || FileOps.NoRecycleBinReason(folder) != null;
        using (var dialog = new DeleteDialog(what, permanent,
                   permanent ? null : FileOps.NoRecycleBinReason(folder), FileOps.IsNetwork(folder)))
        {
            dialog.ShowDialog(this);
            choice = dialog.Result;
        }
        if (choice == DeleteDialog.Choice.Cancel) return;

        var paths = targets.Select(t => t.FullPath).ToList();
        if (choice == DeleteDialog.Choice.Background)
        {
            StartBackgroundDelete(paths, permanent, what, folder);
            return;
        }
        var result = FileOps.Delete(Handle, paths, forGood, out var error);

        _activePanel.List.ClearMarks();
        ReloadBothPanels();   // the other panel may be showing the same directory

        switch (result)
        {
            case FileOps.DeleteResult.Done:
                Say($"Deleted {what} {(forGood ? "permanently" : "to the recycle bin")}.", false);
                break;
            case FileOps.DeleteResult.Aborted:
                Say("Delete was cancelled.", false);
                break;
            default:
                Say($"Delete failed: {error}", true);
                break;
        }
    }

    /// <summary>
    /// F8 on a phone or camera. There is no recycle bin there, so it is the sharper question
    /// every time, and the shell's own engine does the deleting - its dialog shows the progress.
    /// </summary>
    private void DeleteOnDevice(List<FsEntry> targets, string what)
    {
        if (_shellBusy) { Say("Something is still running on a device - wait for it to finish.", true); return; }
        // the storages of a device (Internal storage, SD card) are the whole phone - never
        // an item to delete, whatever the shell would make of it
        if (targets.Any(t => Portable.Parent(t.FullPath) is not { } parent || Portable.Parent(parent) == null))
        {
            Say($"{what} is a storage of the device, not a folder - it cannot be deleted.", true);
            return;
        }

        using (var dialog = new DeleteDialog(what, permanent: true))
        {
            dialog.ShowDialog(this);
            if (dialog.Result == DeleteDialog.Choice.Cancel) return;
        }

        var panel = _activePanel;
        var folder = panel.CurrentPath;
        var owner = Handle;
        _shellBusy = true;
        Say($"Deleting {what} from {Portable.DeviceName(panel.CurrentPath)}...", false);
        OffUi(() =>
        {
            var items = targets.Select(t => t.ShellPath ?? Portable.ResolveItem(t.FullPath)
                                            ?? throw new IOException($"{t.DisplayName} is not on the device any more")).ToList();
            return Portable.Delete(owner, items);
        }, (outcome, error) =>
        {
            _shellBusy = false;
            panel.List.ClearMarks();
            if (error == null && outcome!.Done)
            {
                foreach (var p in new[] { _left, _right })
                    if (IsSameFolder(p.CurrentPath, folder)) p.RemoveEntries(targets.Select(t => t.DisplayName));
            }
            else
            {
                ReloadPanels(folder);   // part of it may be gone - the device knows
            }
            if (error != null) Say($"Delete failed: {error.Message}", true);
            else if (outcome!.Aborted) Say("Delete was cancelled.", false);
            else if (outcome.Error != null) Say($"Delete failed: {outcome.Error}", true);
            else Say($"Deleted {what} from the device.", false);
        });
    }

    /// <summary>
    /// F5 and F6. The panel hands over what is marked, the dialog says where to and whether
    /// to run several files at once, and the work happens in <see cref="CopyJob"/> on a
    /// worker thread - the window here only watches it. A move inside one volume never gets
    /// that far: the job renames it and is done.
    /// </summary>
    private void Transfer(bool move)
    {
        var verb = move ? "move" : "copy";
        var sources = _activePanel.List.Target();
        if (sources.Count == 0) { Say($"Nothing to {verb}.", false); return; }
        if (move && InArchive("F6 Move")) return;
        if (move && NetPath.TryGetServerRoot(_activePanel.CurrentPath, out _))
        {
            Say("A share is not a folder - open it and move what is inside.", true);
            return;
        }
        var fromPanel = _activePanel;
        var fromArchive = _activePanel.InArchive;
        if (fromArchive && Portable.IsDevicePath(Other.CurrentPath))
        {
            Say("Unpack to a disk first - a phone or camera cannot take files straight from a ZIP.", true);
            return;
        }

        var withDevice = Portable.IsDevicePath(_activePanel.CurrentPath) || Portable.IsDevicePath(Other.CurrentPath);
        using var dialog = new CopyDialog(sources.Count, sources[0].DisplayName,
            Other.CurrentPath, AppOptions.ParallelCopy, move, device: withDevice);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        var target = dialog.Target;
        if (target.Length == 0) { Say("No destination given.", true); return; }
        if (!withDevice) AppOptions.ParallelCopy = dialog.Parallel;

        if (fromArchive && Portable.IsDevicePath(target))
        {
            Say("Unpack to a disk first - a phone or camera cannot take files straight from a ZIP.", true);
            return;
        }

        // A phone or camera on either side: the shell's copy engine does it (see Portable)
        var fromDevice = Portable.IsDevicePath(_activePanel.CurrentPath);
        if (fromDevice || Portable.IsDevicePath(target))
        {
            string shellTarget;
            try { shellTarget = Environment.ExpandEnvironmentVariables(target); }
            catch (ArgumentException) { shellTarget = target; }
            // a bare name means "here under this name", on the device or on the disk
            if (!Portable.IsDevicePath(shellTarget) && !Path.IsPathRooted(shellTarget) && !NetPath.IsUnc(shellTarget))
                shellTarget = fromDevice ? Portable.Combine(_activePanel.CurrentPath, shellTarget)
                                         : Path.Combine(_activePanel.CurrentPath, shellTarget);
            ShellTransfer(sources, shellTarget, move, shellTarget.EndsWith("\\", StringComparison.Ordinal));
            return;
        }

        bool asFolder;
        try
        {
            target = Environment.ExpandEnvironmentVariables(target);
            // a bare name means "here under this name", not a path relative to the process
            if (!Path.IsPathRooted(target)) target = Path.Combine(_activePanel.CurrentPath, target);
            target = Path.GetFullPath(target);
            // A backslash at the end says "a folder", as it does in Total Commander. Without
            // it a name that is not there yet is the new name of a single item - with it the
            // folder is created and the item goes inside.
            asFolder = target.EndsWith("\\", StringComparison.Ordinal);
            target = LongPath.Clean(target);
        }
        catch (Exception ex)
        {
            Say($"Bad destination: {ex.Message}", true);
            return;
        }

        if (ZipFolder.IsInside(target))
        {
            Say("A ZIP opened in a panel is read only - nothing can be copied into it. Alt+F5 packs a new one.", true);
            return;
        }
        if (fromArchive)
        {
            // out of the archive: always into the folder, each item under its own name
            ExtractTransfer(sources, target);
            return;
        }

        var parallel = dialog.Parallel;
        var start = dialog.Start;
        if (asFolder)
        {
            RunTransfer(sources, target, move, parallel, null, start, fromPanel);
            return;
        }

        // One item pointed at a name that is not there yet is a rename, the way F6 does it
        // in Total Commander - the last part is the new name, not a folder to create.
        // The item itself under another case of its name (docs -> Docs) is a rename too,
        // though Windows says that name "exists".
        string? renameTo = null;
        var caseOnly = sources.Count == 1 && CopyJob.SamePath(sources[0].FullPath, target)
                       && !string.Equals(sources[0].FullPath, target, StringComparison.Ordinal);
        if (caseOnly)
        {
            renameTo = Path.GetFileName(target);
            target = Path.GetDirectoryName(target)!;
        }
        if (caseOnly || sources.Count != 1)
        {
            RunTransfer(sources, target, move, parallel, renameTo, start, fromPanel);
            return;
        }

        // asked off this thread - the destination may be a share that does not answer
        var typed = target;
        OffUi(() =>
        {
            if (LongPath.DirectoryExists(typed)) return null;
            var parent = Path.GetDirectoryName(typed);
            return !string.IsNullOrEmpty(parent) && LongPath.DirectoryExists(parent!) ? parent : null;
        }, (parent, _) =>
        {
            if (parent != null) RunTransfer(sources, parent, move, parallel, Path.GetFileName(typed), start, fromPanel);
            else RunTransfer(sources, typed, move, parallel, null, start, fromPanel);
        });
    }

    /// <summary>
    /// F5/F6 with a phone or camera on either side. The shell's copy engine does the work
    /// and shows its own progress and conflict dialogs; the window stays usable meanwhile,
    /// and both panels reread once it is over. A single item aimed at a name that is not
    /// there gets that name, as on a disk; a backslash at the end means a folder.
    /// </summary>
    private void ShellTransfer(List<FsEntry> sources, string target, bool move, bool asFolder)
    {
        var verb = move ? "move" : "copy";
        if (_shellBusy) { Say("Something is still running on a device - wait for it to finish.", true); return; }

        var toDevice = Portable.IsDevicePath(target);
        if (toDevice)
        {
            target = Portable.Normalize(target);
        }
        else
        {
            try { target = LongPath.Clean(Path.GetFullPath(target)); }
            catch (Exception ex) { Say($"Bad destination: {ex.Message}", true); return; }
        }

        foreach (var source in sources)
        {
            if (string.Equals(source.FullPath, target, StringComparison.OrdinalIgnoreCase) ||
                (source.IsDir && target.StartsWith(source.FullPath + "\\", StringComparison.OrdinalIgnoreCase)))
            {
                Say($"{Portable.Describe(target)} is inside {source.DisplayName} - that would never end.", true);
                return;
            }
        }

        var panel = _activePanel;
        var owner = Handle;
        var what = sources.Count == 1 ? sources[0].DisplayName : $"{sources.Count} items";
        var going = $"{(move ? "Moving" : "Copying")} {what} to {Portable.Describe(target)} - Windows shows the progress.";
        _shellBusy = true;
        Say(going, false);

        // Each item the shell has finished loses its mark at once, as in Total Commander:
        // after a Cancel the marks left are exactly what did not get there, and F5 again
        // carries on. The shell reports by its id, or by the name at the destination; the
        // files inside a copied folder are reported too and simply match nothing.
        var sourceFolder = Portable.IsDevicePath(sources[0].FullPath)
            ? Portable.Parent(sources[0].FullPath)
            : Path.GetDirectoryName(sources[0].FullPath);
        var byId = new Dictionary<string, FsEntry>(StringComparer.Ordinal);
        var byName = new Dictionary<string, FsEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in sources)
        {
            if (s.ShellPath != null) byId[s.ShellPath] = s;
            byName[s.DisplayName] = s;
        }
        var finished = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // names, touched on the UI thread only
        var waiting = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var flushQueued = 0;
        void ItemDone(string? id, string? arrivedAs)
        {
            FsEntry? source = null;
            if (id != null) byId.TryGetValue(id, out source);
            if (source == null && arrivedAs != null) byName.TryGetValue(arrivedAs, out source);
            if (source == null) return;
            waiting.Enqueue(source.DisplayName);
            // one repaint for whatever has piled up - small files finish by the hundred
            if (Interlocked.Exchange(ref flushQueued, 1) == 0 && IsHandleCreated)
                BeginInvoke(() =>
                {
                    Interlocked.Exchange(ref flushQueued, 0);
                    var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    while (waiting.TryDequeue(out var n)) { names.Add(n); finished.Add(n); }
                    if (sourceFolder != null && IsSameFolder(panel.CurrentPath, sourceFolder))
                        panel.List.Mark(e => e.Marked && names.Contains(e.DisplayName), false);
                    if (_shellBusy && sources.Count > 1)
                        Say($"{going} {finished.Count:N0} of {sources.Count:N0} done.", false);
                });
        }

        OffUi(() =>
        {
            // what the shell is given: parsing names on the device, plain paths on a disk
            var items = new List<string>(sources.Count);
            foreach (var s in sources)
            {
                var item = s.ShellPath ?? (Portable.IsDevicePath(s.FullPath) ? Portable.ResolveItem(s.FullPath) : s.FullPath);
                items.Add(item ?? throw new IOException($"{s.DisplayName} is not on the device any more"));
            }

            string? dest;
            string? newName = null;
            var folder = target;   // where the items end up, as a panel path
            if (toDevice)
            {
                dest = Portable.ResolveFolder(target);
                if (dest == null && !asFolder && sources.Count == 1 && Portable.Parent(target) is { } parent)
                {
                    dest = Portable.ResolveFolder(parent);
                    if (dest != null) { newName = Portable.LastName(target); folder = parent; }
                }
                if (dest == null) throw new IOException($"{Portable.Describe(target)} is not on the device - F7 makes a folder there");
            }
            else if (LongPath.DirectoryExists(target))
            {
                dest = target;
            }
            else
            {
                var parent = Path.GetDirectoryName(target);
                if (!asFolder && sources.Count == 1 && !string.IsNullOrEmpty(parent) && LongPath.DirectoryExists(parent!))
                {
                    dest = parent!;
                    newName = Path.GetFileName(target);
                    folder = parent!;
                }
                else
                {
                    Directory.CreateDirectory(LongPath.Prefix(target));
                    dest = target;
                }
            }
            return (Portable.Transfer(owner, items, dest, newName, move, ItemDone), folder, newName);
        }, (result, error) =>
        {
            _shellBusy = false;
            var outcome = result.Item1;
            var folder = result.Item2 ?? target;
            // all through: no mark is left. Cancelled or failed: the ones still marked are
            // what did not make it (the ticks above already took the rest off)
            if (error == null && outcome != null && outcome.Done) panel.List.ClearMarks();
            if (error == null && outcome != null && outcome.Done)
            {
                // the panels on the phone are told what changed; the disks are read again
                var arrived = sources.Select(s => Arrived(s, folder, result.Item3)).ToList();
                foreach (var p in new[] { _left, _right })
                {
                    if (Portable.IsDevicePath(folder) && IsSameFolder(p.CurrentPath, folder))
                        p.AddEntries(arrived, arrived.Count == 1 ? arrived[0].DisplayName : null);
                    if (move && sourceFolder != null && Portable.IsDevicePath(sourceFolder) && IsSameFolder(p.CurrentPath, sourceFolder))
                        p.RemoveEntries(sources.Select(s => s.DisplayName));
                }
                ReloadPanels();
            }
            else
            {
                ReloadPanels(folder, move ? sourceFolder : null);   // some of it may have gone through
            }
            if (error != null) Say($"Cannot {verb} {what}: {error.Message}", true);
            else if (outcome!.Aborted) Say($"The {verb} was cancelled.", false);
            else if (outcome.Error != null) Say($"Cannot {verb} {what}: {outcome.Error}", true);
            else Say($"{(move ? "Moved" : "Copied")} {what} to {Portable.Describe(target)}.", false);
        });
    }

    /// <summary>
    /// The part of F5/F6 that Ctrl+V and a drop share: the sanity checks, the progress
    /// window, the reload and the summary. The sources come from wherever; the destination
    /// is a folder that may not exist yet.
    /// </summary>
    /// <returns>False when the transfer was refused before anything started.</returns>
    private bool RunTransfer(List<FsEntry> sources, string target, bool move, bool parallel,
                             string? renameTo = null, JobStart start = JobStart.Window, FilePanel? from = null)
    {
        // the panel the keys came from - taken now, the user may press Tab while a slow
        // share answers. Its marks are cleared only when the sources are its own (F5/F6);
        // a paste or a drop lands in this panel and has no business with its marks.
        var panel = from ?? _activePanel;
        var verb = move ? "move" : "copy";
        target = LongPath.Clean(target);

        // Two items of one name - from Explorer's search results, say - would land on the
        // same file: the second would replace the first, and a move would then delete both.
        var twice = sources.GroupBy(s => s.DisplayName, StringComparer.OrdinalIgnoreCase)
                           .FirstOrDefault(g => g.Count() > 1);
        if (twice != null && renameTo == null)
        {
            Say($"Two of the items are called {twice.Key} - they would land on each other. Do them one at a time.", true);
            return false;
        }

        foreach (var source in sources)
        {
            if (string.Equals(source.FullPath, target, StringComparison.OrdinalIgnoreCase) ||
                (source.IsDir && target.StartsWith(source.FullPath + "\\", StringComparison.OrdinalIgnoreCase)))
            {
                Say($"{target} is inside {source.DisplayName} - that would never end.", true);
                return false;
            }
        }

        // everything already sitting in the destination folder under its own name has nowhere to go
        if (renameTo == null && sources.All(s =>
                string.Equals(Path.GetDirectoryName(s.FullPath), target, StringComparison.OrdinalIgnoreCase)))
        {
            Say($"Nothing to {verb} - it is already in {target}.", false);
            return false;
        }

        OffUi(() => LongPath.DirectoryExists(target) ? null : Directory.CreateDirectory(LongPath.Prefix(target)), (_, error) =>
        {
            if (error != null) { Say($"Cannot create {target}: {error.Message}", true); return; }
            StartJob(new CopyJob(sources, target, parallel, move) { RenameTo = renameTo }, start, panel, from != null);
        });
        return true;
    }

    /// <summary>
    /// Alt+F5. What is marked goes into one ZIP file, by default in the other panel's
    /// folder and named after the item (several items: after the folder they are in). The
    /// packing is a <see cref="CopyJob"/> too, so it has the same window, background and summary.
    /// </summary>
    private void Pack()
    {
        var fromPanel = _activePanel;
        var sources = _activePanel.List.Target();
        if (sources.Count == 0) { Say("Nothing to pack.", false); return; }
        if (OnDevice("Packing") || InArchive("Packing")) return;

        var name = sources.Count == 1
            ? (sources[0].IsDir ? sources[0].DisplayName : sources[0].NamePart)
            : Path.GetFileName(_activePanel.CurrentPath.TrimEnd('\\'));
        if (string.IsNullOrEmpty(name)) name = "archive";   // the root of a drive has no name
        var folder = NetPath.TryGetServerRoot(Other.CurrentPath, out _) ? _activePanel.CurrentPath : Other.CurrentPath;
        // a.zip marked, both panels in one folder: the offer must not be a.zip itself
        if (sources.Any(s => CopyJob.SamePath(s.FullPath, Path.Combine(folder, name + ".zip")))) name += " packed";

        using var dialog = CopyDialog.ForPacking(sources.Count, sources[0].DisplayName, Path.Combine(folder, name + ".zip"));
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        var typed = dialog.Target;
        if (typed.Length == 0) { Say("No archive name given.", true); return; }
        bool asFolder;
        try
        {
            typed = Environment.ExpandEnvironmentVariables(typed);
            if (!Path.IsPathRooted(typed)) typed = Path.Combine(_activePanel.CurrentPath, typed);
            typed = Path.GetFullPath(typed);
            // a backslash at the end is a folder to pack into, even one that is not there yet
            asFolder = typed.EndsWith("\\", StringComparison.Ordinal);
            typed = LongPath.Clean(typed);
        }
        catch (Exception ex)
        {
            Say($"Bad archive name: {ex.Message}", true);
            return;
        }
        var start = dialog.Start;

        // the disk part off this thread - the destination may be a share that does not answer
        OffUi(() =>
        {
            // an existing folder (or one asked for with a backslash) means "in there, under the offered name"
            var archive = asFolder || LongPath.DirectoryExists(typed) ? Path.Combine(typed, name + ".zip")
                        : typed.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? typed : typed + ".zip";
            var target = Path.GetDirectoryName(archive);
            if (string.IsNullOrEmpty(target)) throw new ArgumentException($"Bad archive name: {archive}");
            if (!LongPath.DirectoryExists(target!)) Directory.CreateDirectory(LongPath.Prefix(target!));
            return archive;
        }, (archive, error) =>
        {
            if (error != null || archive == null) { Say(error?.Message ?? "Bad archive name.", true); return; }

            // a.zip packed into a.zip would replace the item with an archive of nothing
            var itself = sources.FirstOrDefault(s => CopyJob.SamePath(s.FullPath, archive));
            if (itself != null)
            {
                Say($"{itself.DisplayName} is one of the items being packed - choose another archive name.", true);
                return;
            }

            StartJob(new CopyJob(sources, archive), start, fromPanel, true);
        });
    }

    /// <summary>A copy, move or pack on its way: the progress window, straight into the background, or the queue.</summary>
    private void StartJob(CopyJob job, JobStart start, FilePanel panel, bool ownMarks)
    {
        var target = job.Target;
        var progress = new ProgressForm(job) { Home = this };
        progress.WentBackground += () =>
        {
            // the marked files are handed over now - marks made later are the user's again
            if (ownMarks) panel.List.ClearMarks();
            if (!_jobs.Contains(progress)) _jobs.Add(progress);
            UpdateJobStatus();
            Say($"{job.Verb} in the background - click the progress on the right to watch it.", false);
            panel.FocusList();
        };
        progress.Completed += () => FinishTransfer(progress, panel, target, ownMarks);
        _running.Add(new RunningCopy(progress, target, job.Move && ownMarks ? panel.CurrentPath : null, () => job.DoneFiles));
        KeepAwake();
        if (!_refreshTick.Enabled) _refreshTick.Start();
        if (start == JobStart.Queue)
        {
            progress.Enqueue();
            StartNextQueued();   // with nothing else running it does not wait at all
            if (progress.Queued) Say($"{job.Verb} is in the queue - it starts when no other copying is running.", false);
        }
        else if (start == JobStart.Background)
            progress.StartInBackground();   // Background in the dialog - no window, the status line watches it
        else
            progress.ShowDialog(this);      // returns when the job is done - or when it goes to the background
    }

    /// <summary>
    /// Starts the job that has waited longest, once no other copy, move or pack is under
    /// way. A paused one still counts as under way - it was paused, not given up. Deletes
    /// do not hold the queue.
    /// </summary>
    private void StartNextQueued()
    {
        if (_running.Any(r => r.Owner is ProgressForm { Queued: false })) return;
        _jobs.FirstOrDefault(p => p.Queued)?.StartQueued();
    }

    /// <summary>
    /// The end of a copy, move or pack, watched or not: reload, summary, errors. A job that
    /// went to the background already cleared its marks when it left.
    /// </summary>
    private void FinishTransfer(ProgressForm progress, FilePanel panel, string target, bool ownMarks)
    {
        var job = progress.Job;
        var move = job.Move;
        _jobs.Remove(progress);
        _running.RemoveAll(r => ReferenceEquals(r.Owner, progress));
        StartNextQueued();   // before any message about errors - the queue must not wait for an OK
        KeepAwake();
        if (_running.Count == 0) _refreshTick.Stop();
        UpdateJobStatus();
        if (!progress.WasBackground && ownMarks) panel.List.ClearMarks();
        if (!progress.IsDisposed) progress.Dispose();
        if (IsDisposed) return;
        ReloadBothPanels();
        // A network share may answer the first read from its directory cache, which is a
        // few seconds behind the copy - one more quiet look at the target a bit later.
        _lateTargets.Add(target);
        _lateRefresh.Stop();
        _lateRefresh.Start();
        // The SMB client keeps a folder listing for up to 10 s (DirectoryCacheLifetime),
        // so a share gets one more look once that has surely run out.
        if (FileOps.IsNetwork(target))
        {
            _netTargets.Add(target);
            _netRefresh.Stop();
            _netRefresh.Start();
        }

        // the new archive gets the cursor wherever its folder is shown
        if (job.Archive != null && !job.Cancelled)
            foreach (var shown in new[] { _left, _right })
                if (IsSameFolder(shown.CurrentPath, target))
                    shown.Navigate(shown.CurrentPath, Path.GetFileName(job.Archive), quiet: true);

        // counted where each file arrived - worked out from the other counters it came to
        // "Moved -1 items" after a skipped rename and was short by every non-file problem
        var done = job.Copied;
        var summary = job.Archive != null
            ? $"Packed {done} of {job.TotalFiles} files into {job.Archive}"
            : move
            ? $"Moved {done + job.Renamed} items to {target}"
            : $"Copied {done} of {job.TotalFiles} files to {target}";
        // a rename inside one volume moves no bytes at all, which is worth saying
        if (job.Renamed > 0 && job.TotalFiles == 0) summary += " - same volume, nothing copied";
        if (job.Skipped > 0) summary += $", {job.Skipped} skipped";
        if (job.Cancelled) summary += " - cancelled";
        Say(summary + ".", job.Cancelled || job.Errors.Count > 0);
        // a copy watched in its window needs no notice; one in the background does
        if (progress.WasBackground) Announce(summary, job.Cancelled || job.Errors.Count > 0);

        if (job.Errors.Count > 0)
        {
            MessageBox.Show(this,
                string.Join(Environment.NewLine, job.Errors.Take(12).ToArray()) +
                (job.Problems > 12 ? $"{Environment.NewLine}... and {job.Problems - 12} more" : string.Empty),
                $"{job.Problems} {(job.Problems == 1 ? "item" : "items")} could not be {(job.Archive != null ? "packed" : move ? "moved" : "copied")}",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        // quitting waited for the background jobs to stop
        if (_closeWhenIdle && BackgroundIdle) BeginInvoke(new Action(Close));
    }

    // ---- background deletes ----------------------------------------------------------

    /// <summary>Deletes sent to the background and still running.</summary>
    private readonly List<DeleteJob> _deletes = new();

    /// <summary>
    /// F2 in the delete question. The marks are handed over at once, the panel empties as
    /// the items go (the same refresh the copies use), and the status line shows how far it is.
    /// </summary>
    private void StartBackgroundDelete(List<string> paths, bool permanent, string what, string folder)
    {
        var panel = _activePanel;
        var job = new DeleteJob(paths, permanent, folder) { What = what };
        panel.List.ClearMarks();
        _deletes.Add(job);
        _running.Add(new RunningCopy(job, job.Folder, null, () => job.DoneItems));
        KeepAwake();
        if (!_refreshTick.Enabled) _refreshTick.Start();
        UpdateJobStatus();
        Say($"Deleting {what} in the background{(job.ToRecycleBin ? string.Empty : ", permanently")} - click the progress on the right to stop.", false);
        job.Start(() =>
        {
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke(new Action(() => FinishDelete(job, what)));
        });
    }

    private void FinishDelete(DeleteJob job, string what)
    {
        _deletes.Remove(job);
        _running.RemoveAll(r => ReferenceEquals(r.Owner, job));
        KeepAwake();
        if (_running.Count == 0) _refreshTick.Stop();
        UpdateJobStatus();
        if (IsDisposed) return;
        ReloadBothPanels();

        var culture = System.Globalization.CultureInfo.CurrentCulture;
        var how = job.ToRecycleBin ? "to the recycle bin" : "permanently";
        if (job.Cancelled)
        {
            Say(string.Format(culture, "Delete stopped - {0:N0} of {1:N0} files were deleted {2}, the rest is still there.",
                Math.Min(job.DoneFiles, job.TotalFiles), job.TotalFiles, how), true);
            Announce($"Delete of {what} stopped", true);
        }
        else if (job.ErrorCount > 0)
        {
            Say(string.Format(culture, "Deleted {0} {1} - {2:N0} could not be deleted.", what, how, job.ErrorCount), true);
            Announce(string.Format(culture, "Deleted {0} - {1:N0} could not be deleted", what, job.ErrorCount), true);
        }
        else
        {
            Say($"Deleted {what} {how}.", false);
            Announce($"Deleted {what}", false);
        }

        if (job.ErrorCount > 0)
        {
            MessageBox.Show(this,
                string.Join(Environment.NewLine, job.Errors.Take(12).ToArray()) +
                (job.ErrorCount > 12 ? $"{Environment.NewLine}... and {job.ErrorCount - 12} more" : string.Empty),
                $"{job.ErrorCount} could not be deleted",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        if (_closeWhenIdle && BackgroundIdle) BeginInvoke(new Action(Close));
    }

    private BackgroundJobsForm? _jobsWindow;

    /// <summary>The window with a row for every background job - one at a time, brought forward when open.</summary>
    private void ShowJobsWindow()
    {
        if (_jobsWindow is { IsDisposed: false })
        {
            _jobsWindow.Activate();
            return;
        }
        _jobsWindow = new BackgroundJobsForm(() => _jobs, () => _deletes, p => p.ShowAgain(this));
        _jobsWindow.FormClosed += (_, _) => { _jobsWindow?.Dispose(); _jobsWindow = null; };
        _jobsWindow.Show(this);
    }

    /// <summary>
    /// While a copy, move, pack or delete runs, Windows is told not to go to sleep when
    /// left alone - a disk or a share does not always come back from it, and the job
    /// hangs. A closed lid or Sleep from the Start menu still wins; that is the user's
    /// call. Per thread, so always from this one; the screen may still turn off.
    /// </summary>
    private void KeepAwake() =>
        SetThreadExecutionState(_running.Count > 0 ? ES_CONTINUOUS | ES_SYSTEM_REQUIRED : ES_CONTINUOUS);

    private const uint ES_CONTINUOUS = 0x80000000;
    private const uint ES_SYSTEM_REQUIRED = 0x00000001;

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);

    /// <summary>Nothing left running in the background - no copy, no move, no delete.</summary>
    private bool BackgroundIdle => _jobs.Count == 0 && _deletes.Count == 0;

    // ---- background copies ----------------------------------------------------------

    /// <summary>Copies and moves sent to the background and still running.</summary>
    private readonly List<ProgressForm> _jobs = new();
    private readonly Label _jobStatus = new();
    private readonly ThinBar _jobBar = new();
    private readonly Panel _jobBarHost = new();
    private readonly System.Windows.Forms.Timer _jobTick = new() { Interval = 500 };
    private bool _closeWhenIdle;

    /// <summary>
    /// Every copy or move still running, watched or in the background, with the folders
    /// it changes: the target, and for a move also the folder the files leave.
    /// </summary>
    private readonly List<RunningCopy> _running = new();
    private readonly System.Windows.Forms.Timer _refreshTick = new() { Interval = 1500 };
    private readonly System.Windows.Forms.Timer _lateRefresh = new() { Interval = 2000 };
    private readonly HashSet<string> _lateTargets = new(StringComparer.OrdinalIgnoreCase);

    private sealed class RunningCopy
    {
        public RunningCopy(object owner, string target, string? source, Func<int> done)
        {
            Owner = owner;
            Target = target;
            Source = source;
            Done = done;
        }

        /// <summary>The ProgressForm of a copy or move, the DeleteJob of a delete.</summary>
        public object Owner { get; }
        public string Target { get; }
        public string? Source { get; }

        /// <summary>How many files (items for a delete) are done - a change means a refresh.</summary>
        public Func<int> Done { get; }

        /// <summary>Files done at the last refresh - nothing new, no read.</summary>
        public int SeenFiles { get; set; } = -1;
    }

    private static bool IsSameFolder(string a, string b) =>
        string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// While a copy runs, the panels showing its folders fill up as it goes: a quiet
    /// reload every 1.5 s, only when another file got done since the last one, and never
    /// on top of a read that has not come back yet (a slow share would never finish one).
    /// Marks and folder sizes survive the reload - see FilePanel.Navigate.
    /// </summary>
    private void RefreshRunningCopies()
    {
        var due = new List<FilePanel>();
        foreach (var run in _running)
        {
            var files = run.Done();
            if (files == run.SeenFiles) continue;
            run.SeenFiles = files;
            foreach (var panel in new[] { _left, _right })
            {
                var shows = panel.CurrentPath;
                if ((IsSameFolder(shows, run.Target) || (run.Source != null && IsSameFolder(shows, run.Source)))
                    && !due.Contains(panel))
                    due.Add(panel);
            }
        }
        foreach (var panel in due)
            if (!panel.Reading && !panel.Editing) panel.Reload(quiet: true);   // a reload would close a rename box
    }

    private readonly System.Windows.Forms.Timer _netRefresh = new() { Interval = 11000 };
    private readonly HashSet<string> _netTargets = new(StringComparer.OrdinalIgnoreCase);

    private void RefreshLateTargets() => RefreshTargets(_lateRefresh, _lateTargets);

    private void RefreshNetTargets() => RefreshTargets(_netRefresh, _netTargets);

    private void RefreshTargets(System.Windows.Forms.Timer timer, HashSet<string> targets)
    {
        timer.Stop();
        foreach (var panel in new[] { _left, _right })
            if (targets.Any(t => IsSameFolder(panel.CurrentPath, t)) && !panel.Reading)
                panel.Reload(quiet: true);
        targets.Clear();
    }

    /// <summary>The right end of the status line: how far the background jobs are. Hidden when there are none.</summary>
    // ---- the "done" notice ------------------------------------------------------------

    private readonly Label _notice = new();
    private string? _noticeText;
    private bool _noticeError;
    private DateTime _noticeUntil;

    /// <summary>
    /// A background job has finished: said on the right of the status line, in the accent
    /// (in red when something failed), for a few seconds - also while other jobs still
    /// run, where it would otherwise pass unseen. The summary on the left stays as well.
    /// </summary>
    private void Announce(string text, bool error)
    {
        _noticeText = text;
        _noticeError = error;
        _noticeUntil = DateTime.UtcNow.AddSeconds(8);
        UpdateJobStatus();
    }

    private string? ActiveNotice => _noticeText != null && DateTime.UtcNow < _noticeUntil ? _noticeText : null;

    /// <summary>A label on the right sized to its text, but never more than a third of the line.</summary>
    private void FitRight(Label label, string text)
    {
        label.Text = text;
        var width = TextRenderer.MeasureText(text, label.Font).Width + LogicalToDeviceUnits(12);
        label.Width = Math.Min(width, Math.Max(LogicalToDeviceUnits(120), ClientSize.Width / 3));
    }

    private void UpdateJobStatus()
    {
        var notice = ActiveNotice;
        if (notice != null)
        {
            FitRight(_notice, "✓ " + notice);   // a tick: done
            _notice.ForeColor = _noticeError ? Theme.Alarm : Theme.Accent;
            _notice.Visible = true;
        }
        else
        {
            _notice.Visible = false;
        }
        _jobStatus.ForeColor = Theme.Accent;

        if (BackgroundIdle)
        {
            _jobBar.Marquee = false;
            _jobBarHost.Visible = false;
            _jobStatus.Visible = false;
            if (notice != null) { if (!_jobTick.Enabled) _jobTick.Start(); }   // ticks on until the notice runs out
            else _jobTick.Stop();
            return;
        }

        // copies are measured in bytes, deletes in files; with both running, the bar
        // shows the average of the two, which is honest enough for a glance
        long done = 0, total = 0;
        int files = 0, allFiles = 0;
        foreach (var p in _jobs)
        {
            done += p.Job.DoneBytes;
            total += p.Job.TotalBytes;
            files += p.Job.DoneFiles;
            allFiles += p.Job.TotalFiles;
        }
        long deleted = 0, toDelete = 0;
        int items = 0, allItems = 0;
        foreach (var d in _deletes)
        {
            deleted += d.DoneFiles;
            toDelete += d.TotalFiles;
            items += d.DoneItems;
            allItems += d.TotalItems;
        }

        var copyPercent = total > 0 ? (int)Math.Min(100, done * 100 / total) : 0;
        var deletePercent = toDelete > 0 ? (int)Math.Min(100, deleted * 100 / toDelete) : 0;
        var percent = _jobs.Count == 0 ? deletePercent
                    : _deletes.Count == 0 ? copyPercent
                    : (copyPercent + deletePercent) / 2;

        var culture = System.Globalization.CultureInfo.CurrentCulture;
        var count = _jobs.Count + _deletes.Count;
        // Busy without a measure yet: counting, preparing, or one item with the shell. The
        // bar then runs back and forth instead of sitting at 0 %, and the text says why.
        var busy = false;
        if (count > 1)
        {
            // several at once: still the counts, summed per kind - the rows are one click away
            var parts = new List<string>();
            if (_deletes.Count > 0)
                parts.Add(_deletes.Any(d => d.Counting)
                    ? string.Format(culture, "counting {0:N0} files", _deletes.Sum(d => d.FoundFiles))
                    : string.Format(culture, "deleting {0:N0} of {1:N0} files", Math.Min(deleted, toDelete), toDelete));
            if (_jobs.Count > 0)
                parts.Add(allFiles == 0
                    ? "preparing a copy"
                    : string.Format(culture, "copying {0:N0} of {1:N0} files", files, allFiles));
            var held = _jobs.Count(p => p.Job.Paused);
            if (held > 0) parts.Add($"{held} paused");
            var waiting = _jobs.Count(p => p.Queued);
            if (waiting > 0) parts.Add($"{waiting} in the queue");
            _jobStatus.Text = string.Format(culture, "{0} jobs: {1} % - {2} - click for details",
                count, percent, string.Join(", ", parts.ToArray()));
            busy = percent == 0 && held + waiting < count;
        }
        else if (_deletes.Count == 1)
        {
            var d = _deletes[0];
            if (d.Cancelled)
            {
                _jobStatus.Text = "Deleting: stopping...";
                busy = true;
            }
            else if (d.Counting)
            {
                _jobStatus.Text = string.Format(culture, "Deleting: counting files... {0:N0} - click to stop", d.FoundFiles);
                busy = true;
            }
            else if (d.InShell)
            {
                _jobStatus.Text = string.Format(culture, "Deleting: {0} % - item {1} of {2} to the recycle bin - click to stop",
                    percent, Math.Min(items + 1, allItems), allItems);
                busy = true;
            }
            else
            {
                _jobStatus.Text = string.Format(culture, "Deleting: {0} % - {1:N0} of {2:N0} files{3} - click to stop",
                    percent, Math.Min(deleted, toDelete), toDelete, d.Parallel ? " (quick parallel, 8 at once)" : string.Empty);
            }
        }
        else
        {
            var paused = _jobs[0].Job.Paused;
            var queued = _jobs[0].Queued;
            var stage = _jobs[0].Job.Stage;
            _jobStatus.Text = queued
                ? $"{_jobs[0].Job.Verb}: in the queue"
                : stage != null
                ? $"{_jobs[0].Job.Verb}: {(paused ? "paused" : stage)}"
                : string.Format(culture, "{0}: {4}{1} % - {2} of {3} files{5}",
                    _jobs[0].Job.Verb, percent, files, allFiles, paused ? "paused - " : string.Empty,
                    _jobs[0].LeftText is { } left ? $" - {left} left" : string.Empty);
            busy = stage != null && !paused && !queued;
        }
        _jobBar.Marquee = busy;
        FitRight(_jobStatus, _jobStatus.Text);
        _jobStatus.Visible = true;
        _jobBar.Value = percent;
        _jobBarHost.Visible = true;
        if (!_jobTick.Enabled) _jobTick.Start();
    }

    /// <summary>A click on the progress in the status line brings the newest job's window back.</summary>
    private void ShowBackgroundJob()
    {
        // more than one job - the window with a row for each
        if (_jobs.Count + _deletes.Count > 1) { ShowJobsWindow(); return; }

        var progress = _jobs.LastOrDefault(p => !p.Finished && !p.IsDisposed);
        if (progress != null) { progress.ShowAgain(this); return; }

        // A delete has no window of its own - the click is the way to stop it. Deleting
        // file by file stops at the next file; an item with the shell finishes first.
        var running = _deletes.Where(d => !d.Cancelled).ToList();
        if (running.Count == 0) return;
        var answer = MessageBox.Show(this,
            "Stop deleting?\r\n\r\nWhat is deleted already stays deleted; the rest is left as it is.",
            "MHCommander", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
        if (answer != DialogResult.Yes) return;
        foreach (var d in running) d.Cancel();
        UpdateJobStatus();
        Say("Stopping the delete...", false);
    }

    /// <summary>
    /// Disk work for a command, off this thread - on a share that does not answer even
    /// one Directory.Exists is a frozen window. <paramref name="then"/> runs back here
    /// with the result, or with the exception the work threw.
    /// </summary>
    private void OffUi<T>(Func<T> work, Action<T?, Exception?> then)
    {
        Task.Run(work).ContinueWith(t =>
        {
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke(new Action(() =>
            {
                if (t.IsFaulted) then(default, t.Exception!.InnerException ?? t.Exception);
                else then(t.Result, null);
            }));
        });
    }

    private void NewFolder()
    {
        if (InArchive("F7 New folder")) return;
        using var dialog = new InputDialog("New folder", "Name of the new folder:");
        if (dialog.ShowDialog(this) != DialogResult.OK || dialog.Value.Length == 0) return;

        var panel = _activePanel;
        var folder = panel.CurrentPath;
        var name = dialog.Value;
        if (Portable.IsDevicePath(folder))
        {
            if (_shellBusy) { Say("Something is still running on a device - wait for it to finish.", true); return; }
            var owner = Handle;
            _shellBusy = true;
            OffUi(() => Portable.CreateFolder(owner,
                    Portable.ResolveFolder(folder) ?? throw new IOException($"{Portable.Describe(folder)} is not on the device any more"), name),
                (outcome, error) =>
                {
                    _shellBusy = false;
                    if (error != null) { Say($"Cannot create the folder: {error.Message}", true); return; }
                    if (outcome!.Error != null) { Say($"Cannot create the folder: {outcome.Error}", true); return; }
                    var made = new FsEntry
                    {
                        DisplayName = name,
                        FullPath = Portable.Combine(folder, name),
                        NamePart = name,
                        ExtPart = string.Empty,
                        IsDir = true,
                        Modified = DateTime.Now
                    };
                    foreach (var p in new[] { _left, _right })
                        if (IsSameFolder(p.CurrentPath, folder)) p.AddEntries(new[] { made }, name);
                    Say($"Created {Portable.Describe(Portable.Combine(folder, name))} on the device", false);
                });
            return;
        }
        string path;
        try { path = Path.Combine(folder, name); }
        catch (Exception ex) { Say($"Cannot create the folder: {ex.Message}", true); return; }

        OffUi(() => Directory.CreateDirectory(LongPath.Prefix(path)), (_, error) =>
        {
            if (error != null) { Say($"Cannot create the folder: {error.Message}", true); return; }
            if (string.Equals(panel.CurrentPath, folder, StringComparison.OrdinalIgnoreCase)) panel.Navigate(folder, name);
            Say($"Created {path}", false);
        });
    }

    // ---- command line ---------------------------------------------------------------

    /// <summary>
    /// The line under the panels, as Total Commander has it: the active folder as the
    /// prompt, a box to type in. Letters typed in the list stay with the list (that is
    /// the quick search); the box is reached by a click or by Ctrl+Enter, which drops the
    /// name under the cursor into it.
    /// </summary>
    private Control BuildCommandLine()
    {
        var host = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8, 2, 8, 2) };
        _hosts.Add(host);

        _cmdPrompt.AutoSize = false;   // sized by hand in UpdatePrompt - AutoSize would wrap a long path
        _cmdPrompt.Dock = DockStyle.Left;
        _cmdPrompt.TextAlign = ContentAlignment.MiddleLeft;
        _cmdPrompt.Font = Theme.MonoFont;
        _cmdPrompt.ForeColor = Theme.Muted;
        _cmdPrompt.AutoEllipsis = true;
        _cmdPrompt.Padding = new Padding(0, 0, 6, 0);
        _cmdPrompt.Text = ">";

        _cmdLine.Dock = DockStyle.Fill;
        _cmdLine.BorderStyle = BorderStyle.FixedSingle;
        _cmdLine.Font = Theme.MonoFont;
        _cmdLine.TabStop = false;
        _cmdLine.KeyDown += OnCommandKey;
        _cmdLine.GotFocus += (_, _) => Say("Enter runs the command in the active folder, Esc clears, Up/Down browse the history, Ctrl+E lists it.", false);

        _shell.Click += (_, _) => OpenAdminShell();

        host.Controls.Add(_cmdLine);
        host.Controls.Add(_cmdPrompt);
        host.Controls.Add(_shell);   // added last, so it docks first and takes the right end
        return host;
    }

    private void UpdatePrompt()
    {
        var path = _activePanel.CurrentPath;
        _cmdPrompt.Text = path.Length > 0 ? path.TrimEnd('\\') + ">" : ">";
        // long paths eat the box - the prompt gets a third of the window at most and an ellipsis
        var wanted = TextRenderer.MeasureText(_cmdPrompt.Text, _cmdPrompt.Font).Width + _cmdPrompt.Padding.Horizontal;
        _cmdPrompt.Width = Math.Min(wanted, Math.Max(120, ClientSize.Width / 3));
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (_cmdPrompt.IsHandleCreated) UpdatePrompt();
    }

    private static readonly char[] CmdSpecial = " &()[]{}^=;!'+,`~%<>|".ToCharArray();

    /// <summary>Ctrl+Enter / Ctrl+Shift+Enter - the item under the cursor goes into the command line.</summary>
    private void InsertIntoCommandLine(bool fullPath)
    {
        var entry = _activePanel.List.Current;
        if (entry == null) return;
        var text = fullPath ? entry.FullPath : entry.DisplayName;
        // cmd splits on more than spaces: report&calc.exe unquoted would run calc.exe
        if (text.IndexOfAny(CmdSpecial) >= 0) text = "\"" + text + "\"";

        var at = _cmdLine.SelectionStart;
        _cmdLine.Text = _cmdLine.Text.Insert(at, text + " ");
        _cmdLine.SelectionStart = at + text.Length + 1;
        _cmdLine.Focus();
    }

    /// <summary>
    /// A character typed on the file list. The command line takes it and keeps the focus,
    /// so the rest of "cd .." lands there too; Enter runs it, Esc clears it and goes back.
    /// </summary>
    private void TypeIntoCommandLine(char c)
    {
        _cmdLine.Focus();
        _cmdLine.SelectionStart = _cmdLine.TextLength;
        _cmdLine.SelectionLength = 0;
        _cmdLine.SelectedText = c.ToString();
    }

    private void OnCommandKey(object? sender, KeyEventArgs e)
    {
        switch (e.KeyCode)
        {
            case Keys.Enter:
                e.Handled = e.SuppressKeyPress = true;
                // Ctrl+Enter put a name into the line and moved the focus here; a second
                // press (or the key held down) must add the name again, not run the line
                if (e.Control) InsertIntoCommandLine(e.Shift);
                else if (!e.Alt) RunCommand(_cmdLine.Text);
                return;
            case Keys.Escape:
                e.Handled = e.SuppressKeyPress = true;
                _cmdLine.Clear();
                _historyIndex = -1;
                _activePanel.FocusList();
                return;
            case Keys.Up:
            case Keys.Down:
                e.Handled = e.SuppressKeyPress = true;
                BrowseHistory(e.KeyCode == Keys.Up ? -1 : 1);
                return;
        }
    }

    private readonly ContextMenuStrip _historyMenu = new();

    /// <summary>
    /// Ctrl+E - the command history as a menu under the command line, newest first, 1-9
    /// pick. The line is put on the command line to edit or run, not run on its own.
    /// </summary>
    private void ShowCommandHistory()
    {
        if (_historyMenu.Renderer is not ThemeRenderer) _historyMenu.Renderer = new ThemeRenderer();
        _historyMenu.Font = Theme.UiFont;
        _historyMenu.ShowImageMargin = false;
        _historyMenu.Items.Clear();

        var history = Settings.CommandHistory;
        for (var i = history.Count - 1; i >= 0; i--)
        {
            var index = i;
            var command = history[i];
            var caption = (command.Length > 80 ? command.Substring(0, 77) + "..." : command).Replace("&", "&&");
            var n = history.Count - 1 - i;
            var item = new ToolStripMenuItem(n < 9 ? $"&{n + 1}   {caption}" : $"     {caption}");
            item.Click += (_, _) =>
            {
                _historyIndex = index;   // Up/Down carry on from this line
                _cmdLine.Text = command;
                _cmdLine.SelectionStart = command.Length;
                _cmdLine.SelectionLength = 0;
                _cmdLine.Focus();
            };
            _historyMenu.Items.Add(item);
        }
        if (history.Count == 0)
            _historyMenu.Items.Add(new ToolStripMenuItem("No commands run yet") { Enabled = false });

        _historyMenu.Show(_cmdLine.PointToScreen(new Point(0, _cmdLine.Height)));
    }

    /// <summary>Up walks back through the history, Down forward; past the newest the line is empty again.</summary>
    private void BrowseHistory(int step)
    {
        var history = Settings.CommandHistory;
        if (history.Count == 0) return;

        var index = _historyIndex < 0 ? history.Count : _historyIndex;
        index += step;
        if (index < 0) index = 0;
        if (index >= history.Count) { _historyIndex = -1; _cmdLine.Clear(); return; }

        _historyIndex = index;
        _cmdLine.Text = history[index];
        _cmdLine.SelectionStart = _cmdLine.Text.Length;
    }

    /// <summary>
    /// What Enter in the command line does. A cd is done by the panel itself - a child
    /// cmd could only change its own folder. Everything else is handed to cmd /c in the
    /// active folder; a console program flashes past, the way it does in Total Commander,
    /// so a line that starts with a space keeps its window open (cmd /k) instead.
    /// </summary>
    private void RunCommand(string raw)
    {
        var keepOpen = raw.Length > 0 && char.IsWhiteSpace(raw[0]);
        var command = raw.Trim();
        if (command.Length == 0) { _activePanel.FocusList(); return; }
        Settings.Remember(command);
        _historyIndex = -1;
        _cmdLine.Clear();

        var folder = _activePanel.CurrentPath;
        var lower = command.ToLowerInvariant();

        // cd, cd.., cd\, cd /d D:\x and chdir - the spellings a console takes
        var cd = lower == "cd" || lower.StartsWith("cd ") || lower.StartsWith("cd\\") || lower.StartsWith("cd/") || lower.StartsWith("cd.")
                 ? 2 : lower == "chdir" || lower.StartsWith("chdir ") ? 5 : 0;
        if (cd > 0)
        {
            var where = command.Substring(cd).Trim();
            // /d only tells cmd it may change the drive too - the panel always may
            if (where.StartsWith("/d ", StringComparison.OrdinalIgnoreCase)) where = where.Substring(3).Trim();
            where = where.Trim('"');
            if (where.Length == 0) { _activePanel.FocusList(); return; }
            if (where == "..") { _activePanel.GoUp(); _activePanel.FocusList(); return; }
            _activePanel.Navigate(_activePanel.Resolve(where));
            _activePanel.FocusList();
            return;
        }

        // a bare drive letter switches the panel, as it would in a console
        if (command.Length == 2 && command[1] == ':' && char.IsLetter(command[0]))
        {
            _activePanel.Navigate(command.ToUpperInvariant() + "\\");
            _activePanel.FocusList();
            return;
        }

        if (NetPath.TryGetServerRoot(folder, out _)) { Say("A server root has no folder to run a command in.", true); return; }
        if (Portable.IsDevicePath(folder)) { Say("A phone or camera has no folder to run a command in.", true); return; }
        if (ZipFolder.IsInside(folder)) { Say("A ZIP opened in a panel has no folder to run a command in.", true); return; }

        try
        {
            // cmd refuses a \\server\share current directory and falls back to C:\Windows -
            // "del *.bak" would then run there. pushd maps the share to a spare letter for
            // the run; popd gives the letter back.
            // /s with the whole line in one pair of quotes: without it cmd strips the first
            // and the last quote of the line and "my file.txt" or "a b.exe" "c d" fall apart.
            var unc = NetPath.IsUnc(folder);
            var line = !unc ? command
                     : keepOpen ? $"pushd \"{folder}\" && {command}"
                     : $"pushd \"{folder}\" && {command} & popd";
            var info = new ProcessStartInfo("cmd.exe", "/s " + (keepOpen ? "/k" : "/c") + " \"" + line + "\"")
            {
                WorkingDirectory = unc ? Environment.SystemDirectory : folder,
                UseShellExecute = true
            };
            var process = Process.Start(info);
            Say($"Running: {command}", false);
            if (process == null) return;

            // the panels reread themselves once the command is done - it may have made files
            Task.Run(() => process.WaitForExit()).ContinueWith(_ =>
            {
                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke(() => { ReloadBothPanels(); Say($"Finished: {command}", false); });
            });
        }
        catch (Exception ex)
        {
            Say($"Cannot run {command}: {ex.Message}", true);
        }
        _activePanel.FocusList();
    }

    // ---- clipboard and drop ---------------------------------------------------------

    private const string PreferredDropEffect = "Preferred DropEffect";

    /// <summary>Ctrl+C / Ctrl+X - the marked files go on the clipboard in the format Explorer uses.</summary>
    private void CopyToClipboard(bool cut)
    {
        var targets = _activePanel.List.Target();
        if (targets.Count == 0) { Say("Nothing to put on the clipboard.", false); return; }
        if (OnDevice("The clipboard") || InArchive("The clipboard")) return;

        var list = new System.Collections.Specialized.StringCollection();
        list.AddRange(targets.Select(t => t.FullPath).ToArray());

        var data = new DataObject();
        data.SetFileDropList(list);
        // Explorer reads this to tell a cut from a copy; the value is DROPEFFECT_MOVE or _COPY
        data.SetData(PreferredDropEffect, new MemoryStream(BitConverter.GetBytes(cut ? (int)DragDropEffects.Move : (int)DragDropEffects.Copy)));

        try
        {
            Clipboard.SetDataObject(data, true);
            Say($"{targets.Count} item{(targets.Count == 1 ? "" : "s")} {(cut ? "cut" : "copied")} to the clipboard.", false);
        }
        catch (Exception ex)
        {
            Say($"Clipboard is busy: {ex.Message}", true);
        }
    }

    /// <summary>Ctrl+Shift+C - the full paths as text, one per line.</summary>
    private void CopyPathsToClipboard()
    {
        var targets = _activePanel.List.Target();
        if (targets.Count == 0) return;
        try
        {
            Clipboard.SetText(string.Join(Environment.NewLine, targets.Select(t => t.FullPath).ToArray()));
            Say($"{targets.Count} path{(targets.Count == 1 ? "" : "s")} copied as text.", false);
        }
        catch (Exception ex)
        {
            Say($"Clipboard is busy: {ex.Message}", true);
        }
    }

    /// <summary>Ctrl+V - whatever Explorer or the other panel put there lands in the active folder.</summary>
    private void PasteFromClipboard()
    {
        IDataObject? data;
        try { data = Clipboard.GetDataObject(); }
        catch (Exception ex) { Say($"Clipboard is busy: {ex.Message}", true); return; }

        if (data == null || !data.GetDataPresent(DataFormats.FileDrop)) { Say("No files on the clipboard.", false); return; }
        if (data.GetData(DataFormats.FileDrop) is not string[] paths || paths.Length == 0) return;

        var move = false;
        if (data.GetData(PreferredDropEffect) is MemoryStream stream && stream.Length >= 4)
        {
            var bytes = new byte[4];
            stream.Position = 0;
            if (stream.Read(bytes, 0, 4) == 4) move = (BitConverter.ToInt32(bytes, 0) & (int)DragDropEffects.Move) != 0;
        }

        // a cut is used once - but only when the paste was taken; a refused one keeps it
        if (TransferPaths(paths, _activePanel.CurrentPath, move) && move) { try { Clipboard.Clear(); } catch { /* busy */ } }
    }

    private void OnFilesDropped(FilePanel panel, string[] paths, bool move, string target)
    {
        SetActive(panel);
        TransferPaths(paths, target, move);
        panel.FocusList();
    }

    /// <summary>Paths from outside the panels - looked up, then through the same job as F5.</summary>
    private bool TransferPaths(string[] paths, string target, bool move)
    {
        var sources = paths.Select(FsEntry.FromPath).Where(e => e != null).Select(e => e!).ToList();
        if (sources.Count == 0) { Say("None of those files is there any more.", true); return false; }
        if (NetPath.TryGetServerRoot(target, out _)) { Say("A server root is not a folder.", true); return false; }
        if (ZipFolder.IsInside(target)) { Say("A ZIP opened in a panel is read only - nothing can be put into it.", true); return false; }
        if (Portable.IsDevicePath(target)) { ShellTransfer(sources, target, move, asFolder: true); return true; }
        return RunTransfer(sources, target, move, AppOptions.ParallelCopy);
    }

    // ---- context menu ---------------------------------------------------------------

    /// <summary>Tag of a menu entry that stays enabled with nothing under the cursor.</summary>
    private const string Always = "always";

    private void BuildMenu()
    {
        _menu.Renderer = new ThemeRenderer();
        _menu.Font = Theme.UiFont;
        _menu.ShowImageMargin = false;

        void Add(string text, Action action, string? shortcut = null)
        {
            var item = new ToolStripMenuItem(text) { ShortcutKeyDisplayString = shortcut };
            item.Click += (_, _) => { action(); if (!IsDisposed && !_activePanel.Editing) _activePanel.FocusList(); };
            _menu.Items.Add(item);
        }

        Add("Open", () => _activePanel.EnterCurrent(), "Enter");
        Add("View", View, "F3");
        Add("Edit", EditFile, "F4");
        Add("Run as administrator", RunAsAdmin);
        _menu.Items.Add(new ToolStripSeparator());
        Add("Copy...", () => Transfer(false), "F5");
        Add("Move...", () => Transfer(true), "F6");
        Add("Pack to ZIP...", Pack, "Alt+F5");
        Add("Rename", Rename, "Shift+F6");
        Add("Multi-rename...", MultiRenameSelected, "Ctrl+M");
        Add("Delete", () => DeleteSelected(false), "F8");
        _menu.Items.Add(new ToolStripSeparator());
        Add("Copy to clipboard", () => CopyToClipboard(false), "Ctrl+C");
        Add("Cut to clipboard", () => CopyToClipboard(true), "Ctrl+X");
        Add("Paste here", PasteFromClipboard, "Ctrl+V");
        Add("Copy path as text", CopyPathsToClipboard, "Ctrl+Shift+C");
        _menu.Items.Add(new ToolStripSeparator());
        Add("Find files...", FindFiles, "Alt+F7");
        Add("Compare folders", CompareFolders, "Shift+F2");
        _menu.Items[_menu.Items.Count - 1].Tag = Always;
        Add("Folder size", () => { var c = _activePanel.List.Current; if (c != null) _activePanel.ComputeSize(c); }, "Space");
        Add("Properties", Properties, "Alt+Enter");
        Add("Open console here", OpenTerminal, "Ctrl+T");
        _menu.Items.Add(new ToolStripSeparator());
        Add("Editors for F4...", EditEditors);
        Add("Add to Start menu", AddToStartMenu);
        _menu.Items.Add(new ToolStripSeparator());
        Add("Check for updates now", () => StartUpdateCheck(announce: true));
        _menu.Items[_menu.Items.Count - 1].Tag = Always;
        // the renderer draws no check marks (no image margin), so the state is in the words
        var auto = new ToolStripMenuItem { Tag = Always };
        auto.Click += (_, _) =>
        {
            Settings.CheckUpdates = !Settings.CheckUpdates;
            SaveOptions();
            Say(Settings.CheckUpdates
                ? "MHCommander will ask www.mhsw.net for a newer version at start - the F1 help says what is sent."
                : "The update check at start is off. Nothing is sent to www.mhsw.net.", false);
            if (!IsDisposed && !_activePanel.Editing) _activePanel.FocusList();
        };
        _menu.Opening += (_, _) => auto.Text = Settings.CheckUpdates
            ? "Check for updates at start: on"
            : "Check for updates at start: off";
        _menu.Items.Add(auto);
    }

    // ---- favorite folders (Ctrl+D) ---------------------------------------------------

    private readonly ContextMenuStrip _favMenu = new();

    /// <summary>
    /// The favorites as a menu under the active panel's path bar: 1-9 jump straight to
    /// an entry, then adding the current folder and the editor. Rebuilt on every open,
    /// so it always shows the list as it is now.
    /// </summary>
    private void ShowFavorites()
    {
        if (_favMenu.Renderer is not ThemeRenderer) _favMenu.Renderer = new ThemeRenderer();
        _favMenu.Font = Theme.UiFont;
        _favMenu.ShowImageMargin = false;
        _favMenu.Items.Clear();

        void Add(string text, Action action, string? right = null, bool enabled = true)
        {
            var item = new ToolStripMenuItem(text) { ShortcutKeyDisplayString = right, Enabled = enabled };
            item.Click += (_, _) => { action(); if (!IsDisposed && !_activePanel.Editing) _activePanel.FocusList(); };
            _favMenu.Items.Add(item);
        }

        var favorites = Settings.Favorites;
        for (var i = 0; i < favorites.Count; i++)
        {
            var fav = favorites[i];
            var caption = fav.Caption.Replace("&", "&&");   // a lone & would turn into a mnemonic
            var text = i < 9 ? $"&{i + 1}   {caption}" : $"     {caption}";
            Add(text, () => GoToFavorite(fav), ShortenPath(fav.Path).Replace("&", "&&"));
        }
        if (favorites.Count == 0) Add("No favorite folders yet", () => { }, enabled: false);

        _favMenu.Items.Add(new ToolStripSeparator());
        Add("&Add current folder...", AddCurrentToFavorites);
        Add("&Edit favorites...", EditFavorites);

        _favMenu.Show(_activePanel.MenuAnchor);
    }

    /// <summary>Long paths shown as their head and tail, so the menu stays a sane width.</summary>
    private static string ShortenPath(string path)
    {
        const int max = 60;
        if (path.Length <= max) return path;
        return path.Substring(0, 20) + "..." + path.Substring(path.Length - (max - 23));
    }

    private void GoToFavorite(Favorite fav)
    {
        _activePanel.Navigate(Environment.ExpandEnvironmentVariables(fav.Path));
        _activePanel.FocusList();
    }

    private void AddCurrentToFavorites()
    {
        var path = _activePanel.CurrentPath;
        var index = Settings.Favorites.FindIndex(f => string.Equals(
            f.Path.TrimEnd('\\'), path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));
        if (index >= 0)
        {
            Say($"{path} is already favorite number {index + 1}.", false);
            return;
        }

        using var dialog = new FavoriteDialog("Add favorite", new Favorite(string.Empty, path));
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        Settings.Favorites.Add(dialog.Result);
        SaveOptions();
        var n = Settings.Favorites.Count;
        Say(n <= 9
            ? $"Added to favorites - Ctrl+D, {n} goes there."
            : "Added to favorites - Ctrl+D shows it; only the first nine have a number key.", false);
    }

    private void EditFavorites()
    {
        using var dialog = new FavoritesForm(Settings.Favorites, _activePanel.CurrentPath);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        Settings.Favorites.Clear();
        Settings.Favorites.AddRange(dialog.Items);
        SaveOptions();
        Say($"Favorites saved - {Settings.Favorites.Count} folder(s).", false);
    }

    private void ShowMenu(FilePanel panel, Point screen)
    {
        SetActive(panel);
        var current = panel.List.Current;
        var onItem = current is { IsParent: false };
        foreach (ToolStripItem item in _menu.Items)
        {
            // with nothing under the cursor only the folder-level entries make sense
            if (item is ToolStripMenuItem m)
                m.Enabled = onItem || m.Tag is Always || m.Text is "Paste here" or "Open console here" or "Properties" or "Editors for F4..." or "Add to Start menu";
        }
        _menu.Show(screen);
    }

    // ---- keyboard -------------------------------------------------------------------

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        // While a path or a filter is being typed the text box owns the keyboard - otherwise
        // Backspace would walk up a folder instead of deleting a character.
        if (_left.Editing || _right.Editing) return base.ProcessCmdKey(ref msg, keyData);

        // The command line keeps its own keys - Backspace, Enter, the arrows - and Tab
        // hands the focus back to the list. Only the function keys still reach the table.
        if (_cmdLine.Focused)
        {
            if (keyData == Keys.Tab) { _activePanel.FocusList(); return true; }
            if (keyData == (Keys.Control | Keys.E)) { ShowCommandHistory(); return true; }
            var key = keyData & Keys.KeyCode;
            if (key < Keys.F1 || key > Keys.F12) return base.ProcessCmdKey(ref msg, keyData);
        }

        var inList = _activePanel.List.Focused;
        switch (keyData)
        {
            case Keys.Tab: SwitchPanel(); return true;
            case Keys.F1: ShowHelp(); return true;
            case Keys.Back: _activePanel.GoUp(); return true;
            case Keys.F2: _activePanel.Reload(); return true;
            case Keys.F3: View(); return true;
            case Keys.F4: EditFile(); return true;
            case Keys.F5: Transfer(false); return true;
            case Keys.F6: Transfer(true); return true;
            case Keys.Shift | Keys.F2: CompareFolders(); return true;
            case Keys.Shift | Keys.F6: Rename(); return true;
            case Keys.Control | Keys.M: MultiRenameSelected(); return true;
            case Keys.F7: NewFolder(); return true;
            case Keys.F8: DeleteSelected(false); return true;
            case Keys.Shift | Keys.F8: DeleteSelected(true); return true;
            case Keys.F9: _activePanel.Reload(); return true;
            case Keys.F10: Close(); return true;
            case Keys.Alt | Keys.F1: _left.ShowDrives(); return true;
            case Keys.Alt | Keys.F2: _right.ShowDrives(); return true;
            case Keys.Alt | Keys.F5: Pack(); return true;
            case Keys.Alt | Keys.F7: FindFiles(); return true;
            case Keys.Alt | Keys.Enter: Properties(); return true;
            case Keys.Alt | Keys.Shift | Keys.Enter: _activePanel.ComputeAllSizes(); return true;
            case Keys.Control | Keys.R: _activePanel.Reload(); return true;
            case Keys.Control | Keys.U: SwapPanels(); return true;
            case Keys.Control | Keys.Left: SameFolder(); return true;
            case Keys.Control | Keys.H: _chkHidden.Checked = !_chkHidden.Checked; return true;
            case Keys.Control | Keys.S: _activePanel.BeginFilter(); return true;
            case Keys.Control | Keys.T: OpenTerminal(); return true;
            case Keys.Control | Keys.PageUp: _activePanel.GoUp(); return true;
            case Keys.Control | Keys.PageDown: _activePanel.EnterCurrent(); return true;
            case Keys.Control | Keys.F3: _activePanel.ToggleSort(SortKey.Name); return true;
            case Keys.Control | Keys.F4: _activePanel.ToggleSort(SortKey.Ext); return true;
            case Keys.Control | Keys.F5: _activePanel.ToggleSort(SortKey.Size); return true;
            case Keys.Control | Keys.F6: _activePanel.ToggleSort(SortKey.Date); return true;
            case Keys.Control | Keys.Enter: InsertIntoCommandLine(false); return true;
            case Keys.Control | Keys.Shift | Keys.Enter: InsertIntoCommandLine(true); return true;
            case Keys.Control | Keys.E: ShowCommandHistory(); return true;

            // the way in for a UNC path - no drive letter stands for \\server\share
            case Keys.Control | Keys.P:
            case Keys.Control | Keys.L: _activePanel.BeginEditPath(); return true;
            case Keys.Control | Keys.D: ShowFavorites(); return true;

            // history of the active panel, the way a browser does it
            case Keys.Alt | Keys.Left: _activePanel.GoBack(); _activePanel.FocusList(); return true;
            case Keys.Alt | Keys.Right: _activePanel.GoForward(); _activePanel.FocusList(); return true;
            case Keys.Alt | Keys.Down: ShowRecent(); return true;
            case Keys.Shift | Keys.F4: NewFile(); return true;

            // These only count while the file list itself has focus, so they cannot fire
            // from the drive box, the command line or a toolbar control.
            case Keys.Delete when inList: DeleteSelected(false); return true;
            case Keys.Shift | Keys.Delete when inList: DeleteSelected(true); return true;
            case Keys.Control | Keys.C when inList: CopyToClipboard(false); return true;
            case Keys.Control | Keys.X when inList: CopyToClipboard(true); return true;
            case Keys.Control | Keys.V when inList: PasteFromClipboard(); return true;
            case Keys.Control | Keys.Shift | Keys.C when inList: CopyPathsToClipboard(); return true;
            case Keys.Escape when inList: if (_activePanel.ClearFilter()) Say("Filter cleared.", false); return true;
            case Keys.Add when inList: MarkByMask(true); return true;
            case Keys.Subtract when inList: MarkByMask(false); return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    /// <summary>Numpad + and - : the mask dialog, then mark or unmark what it matches.</summary>
    private void MarkByMask(bool mark)
    {
        using var dialog = new InputDialog(mark ? "Mark files" : "Unmark files",
            (mark ? "Mark" : "Unmark") + " files matching (e.g. *.jpg *.png):", "*");
        if (dialog.ShowDialog(this) != DialogResult.OK || dialog.Value.Length == 0) return;
        _activePanel.MarkByMask(dialog.Value, mark);
    }

    /// <summary>Where the signature in the footer leads.</summary>
    private const string Website = "https://www.mhsw.net";

    /// <summary>
    /// Only the name at the end of the signature is the link, not the "(C) " in front of
    /// it. It is worked out from the text, so a changed copyright string still underlines
    /// the right half.
    /// </summary>
    private static LinkArea SignatureLinkArea
    {
        get
        {
            int i = Copyright.IndexOf("MHSW", StringComparison.OrdinalIgnoreCase);
            return i < 0 ? new LinkArea(0, Copyright.Length) : new LinkArea(i, Copyright.Length - i);
        }
    }

    /// <summary>Hands the site to whatever the machine uses for http.</summary>
    private void OpenWebsite()
    {
        try { Process.Start(new ProcessStartInfo(Website) { UseShellExecute = true }); }
        catch (Exception ex) { Say("Could not open " + Website + ": " + ex.Message, true); }
    }
}
