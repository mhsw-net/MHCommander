using System.Globalization;

namespace MHCommander;

/// <summary>
/// The window a running <see cref="CopyJob"/> is watched through. The job writes plain
/// counters on its own thread; this reads them on a timer, ten times a second - a
/// repaint per file would cost more than the copying does.
///
/// Pause holds the job where it is, in the middle of a file too, until Resume.
///
/// Background hides the window and ends the modal loop, and the job carries on; the main
/// window shows its progress in the status line and can bring this back. A question
/// the job has to ask (overwrite, not enough space) brings it back by itself.
/// <see cref="Completed"/> fires once the job is over and the window is closed - the
/// owner does the summary and disposes the form there, whichever way it was watched.
/// </summary>
internal sealed class ProgressForm : ThemedForm
{
    private readonly CopyJob _job;
    private readonly Label _head = new();
    private readonly Label _stats = new();
    private readonly Label _left = new();
    private readonly TimeLeft _timeLeft = new();
    private readonly ThinBar _bar = new();
    private readonly Button _cancel = new ThemeButton();
    private readonly Button _background = new ThemeButton();
    private readonly Button _pause = new ThemeButton();
    private readonly string _doing;

    // one line per copying thread: what it holds and how far it is
    private readonly Label[] _slotNames;
    private readonly ThinBar[] _slotBars;
    private readonly System.Windows.Forms.Timer _tick = new() { Interval = 100 };

    private DateTime _started = DateTime.UtcNow;
    private bool _finished;

    /// <summary>The job is over and the window closed. Raised on the UI thread, exactly once.</summary>
    public event Action? Completed;

    /// <summary>The window went into the background - raised each time Background is pressed.</summary>
    public event Action? WentBackground;

    /// <summary>Set once the user sent it to the background, even if it came back later.</summary>
    public bool WasBackground { get; private set; }

    public bool Finished => _finished;

    /// <summary>The main window - where the form returns to from the background.</summary>
    public Form? Home { get; set; }

    /// <summary>
    /// Where the job's thread reports back. Not this form: on .NET Framework the end of
    /// ShowDialog destroys its handle, so once the window has gone to the background a
    /// BeginInvoke on it has nowhere to go and the finish would never be heard. The main
    /// window is there for as long as the application is.
    /// </summary>
    private Control Ui => Home ?? (Control)this;
    public CopyJob Job => _job;

    public ProgressForm(CopyJob job)
    {
        _job = job;
        job.AskConflict = Ask;
        job.AskSpace = HasRoom;

        Text = job.Verb;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = MaximizeBox = false;
        ShowIcon = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Theme.Plane;
        Font = Theme.UiFont;
        ControlBox = false;

        _head.SetBounds(14, 14, 492, 20);
        _head.ForeColor = Theme.Ink;
        _head.Font = Theme.UiBold;
        var doing = job.Verb;
        _doing = job.Archive != null ? $"{doing} into {Path.GetFileName(job.Archive)}"
                   : job.Workers > 1 ? $"{doing} - up to {job.Workers} files at once" : doing;
        _head.Text = _doing;

        _bar.SetBounds(14, 42, 492, 10);
        _bar.Maximum = 1000;

        _stats.SetBounds(14, 64, 492, 20);
        _stats.ForeColor = Theme.Muted;
        _stats.Font = Theme.SmallFont;

        _left.SetBounds(14, 84, 492, 20);
        _left.ForeColor = Theme.Ink;
        _left.Font = Theme.SmallFont;

        // Every thread gets its own line. With one worker this is the single file being
        // copied; with eight it is what makes the parallel run visible at all.
        _slotNames = new Label[job.Workers];
        _slotBars = new ThinBar[job.Workers];
        var y = 114;
        for (var i = 0; i < job.Workers; i++)
        {
            var name = new Label
            {
                ForeColor = Theme.Muted,
                Font = Theme.SmallFont,
                AutoEllipsis = true,
                Text = "idle"
            };
            name.SetBounds(14, y, 492, 16);

            var bar = new ThinBar { Maximum = 1000 };
            bar.SetBounds(14, y + 16, 492, 6);

            _slotNames[i] = name;
            _slotBars[i] = bar;
            Controls.Add(name);
            Controls.Add(bar);
            y += 30;
        }

        ClientSize = new Size(520, y + 46);

        _cancel.Text = "Cancel";
        _cancel.SetBounds(422, y + 8, 84, 28);
        _cancel.FlatStyle = FlatStyle.Flat;
        _cancel.BackColor = Theme.ButtonFace;
        _cancel.ForeColor = Theme.Ink;
        _cancel.FlatAppearance.BorderColor = Theme.ButtonEdge;
        _cancel.Click += (_, _) => { _cancel.Enabled = false; _cancel.Text = "Stopping"; Cancel(); };

        _background.Text = "Background";
        _background.SetBounds(318, y + 8, 94, 28);
        _background.FlatStyle = FlatStyle.Flat;
        _background.BackColor = Theme.ButtonFace;
        _background.ForeColor = Theme.Ink;
        _background.FlatAppearance.BorderColor = Theme.ButtonEdge;
        _background.Click += (_, _) => GoBackground();

        _pause.Text = "Pause";
        _pause.SetBounds(224, y + 8, 84, 28);
        _pause.Click += (_, _) => TogglePause();

        // in the order they stand on the screen, for the arrows and Tab
        Controls.AddRange(new Control[] { _head, _bar, _stats, _left, _pause, _background, _cancel });
        ActiveControl = _background;   // Enter or Space right after the copy dialog must not pause it
        _tick.Tick += (_, _) => Show(_job);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        // started in the background it is already running, and this does nothing; one
        // looked at while it waits in the queue goes on waiting
        if (!Queued) StartJob();
    }

    /// <summary>
    /// Starts the job without ever showing the window - Background in the F5/F6 dialog.
    /// The counters keep being read on the timer, so the window is up to date the
    /// moment a click in the status line or a question brings it up.
    /// </summary>
    public void StartInBackground()
    {
        WasBackground = true;
        StartJob();
        WentBackground?.Invoke();
    }

    /// <summary>Waiting for the other copies to finish; the main window starts it when its turn comes.</summary>
    public bool Queued { get; private set; }

    /// <summary>Into the background like <see cref="StartInBackground"/>, but not started yet.</summary>
    public void Enqueue()
    {
        Queued = true;
        WasBackground = true;
        _tick.Start();
        WentBackground?.Invoke();
    }

    /// <summary>Its turn - or the user does not want to wait for it.</summary>
    public void StartQueued()
    {
        if (!Queued) return;
        Queued = false;
        StartJob();
    }

    /// <summary>
    /// Stops the job. One still in the queue is let go as well: it sees the Cancel before
    /// it touches a file, and ends the same way as any other.
    /// </summary>
    public void Cancel()
    {
        _job.Cancel();
        StartQueued();
    }

    /// <summary>
    /// Pause or go on - the button here and the one in the Background jobs window. For a
    /// job in the queue the same button is Start now.
    /// </summary>
    public void TogglePause()
    {
        if (_finished || _job.Cancelled) return;
        if (Queued) StartQueued();
        else if (_job.Paused) _job.Resume();
        else _job.Pause();
        Show(_job);
    }

    private bool _running;

    private void StartJob()
    {
        if (_running) return;
        _running = true;
        _started = DateTime.UtcNow;   // not the time spent in the queue
        _tick.Start();
        var ui = Ui;
        Task.Run(() => _job.Run()).ContinueWith(_ =>
        {
            if (ui.IsDisposed || !ui.IsHandleCreated) return;
            ui.BeginInvoke(new Action(() => { _finished = true; _tick.Stop(); if (!IsDisposed) Close(); }));
            // a separate step, so a modal loop is over before the owner shows its summary
            ui.BeginInvoke(new Action(() => Completed?.Invoke()));
        });
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // Hiding a modal window counts as closing it - the modal loop notices a moment
        // after Hide and closes then. Going to the background is exactly that, and the job
        // must go on; it is only watched from the status line now.
        if (!_finished && !Visible && WasBackground) { base.OnFormClosing(e); return; }

        // The main window is closing and asks about its background jobs itself. Windows
        // asks the owned windows first - stopping here cancelled a job brought back on
        // screen before the user had answered "Stop and quit?" with No.
        if (!_finished && e.CloseReason == CloseReason.FormOwnerClosing) { e.Cancel = true; return; }

        // the job has to stop before its window does, or the copy runs on unwatched
        if (!_finished) { e.Cancel = true; Cancel(); return; }
        _tick.Stop();
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        // not in OnFormClosed: a window that went to the background may never see a close
        if (disposing) _tick.Dispose();
        base.Dispose(disposing);
    }

    /// <summary>
    /// Hides the window and lets the job run on. Hiding is also what ends ShowDialog, so
    /// the owner gets its window back while the copy goes on.
    /// </summary>
    private void GoBackground()
    {
        if (_finished) return;
        WasBackground = true;
        Hide();
        WentBackground?.Invoke();
    }

    /// <summary>Back from the background, not modal any more - the main window stays usable.</summary>
    public void ShowAgain(IWin32Window owner)
    {
        if (_finished || IsDisposed) return;
        if (Visible) { Activate(); return; }
        Show(owner);
    }

    /// <summary>A question from the job needs the window on screen; runs on the UI thread.</summary>
    private void ComeBack()
    {
        if (!Visible)
        {
            if (Home != null) Show(Home);
            else Show();
        }
        Activate();
    }

    /// <summary>Esc asks the job to stop, it does not abandon it.</summary>
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape) { Cancel(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    /// <summary>What the button of <see cref="TogglePause"/> says right now.</summary>
    public string PauseText => Queued ? "Start now" : _job.Paused ? "Resume" : "Pause";

    /// <summary>The guess for the rows and the status line, "5 min 12 s"; null when there is none to show.</summary>
    public string? LeftText => Queued || _job.Paused || _job.Cancelled || _job.Stage != null ? null : _timeLeft.Text;

    /// <summary>One pass over the counters, ten times a second.</summary>
    private void Show(CopyJob job)
    {
        var done = job.DoneBytes;
        var total = job.TotalBytes;
        var paused = job.Paused;

        _head.Text = Queued ? _doing + " - in the queue" : paused ? _doing + " - paused" : _doing;
        _pause.Text = PauseText;
        _pause.Enabled = !job.Cancelled;

        _bar.Value = total > 0 ? (int)Math.Min(1000, done * 1000 / total) : 0;

        var running = 0;
        for (var i = 0; i < _slotNames.Length; i++)
        {
            var slot = job.Slots[i];
            var file = slot.File;
            if (file.Length == 0)
            {
                _slotNames[i].Text = Queued ? "waiting" : job.Stage != null ? "Preparing..." : "idle";
                _slotNames[i].ForeColor = Theme.Muted;
                _slotBars[i].Value = 0;
                continue;
            }

            running++;
            var waiting = slot.Waiting;
            _slotNames[i].Text = waiting != null
                ? $"{Path.GetFileName(file)}  -  {waiting}"
                : $"{Path.GetFileName(file)}  -  {Format.Bytes(slot.Done)} of {Format.Bytes(slot.Size)}";
            _slotNames[i].ForeColor = waiting != null ? Theme.Alarm : Theme.Ink;
            _slotBars[i].Value = slot.Size > 0 ? (int)Math.Min(1000, slot.Done * 1000 / slot.Size) : 0;
        }

        if (Queued)
        {
            _stats.Text = "Starts when no other copying is running.";
            _left.Text = string.Empty;
            return;
        }

        var stage = job.Stage;
        if (stage != null)
        {
            _stats.Text = paused ? stage + " - paused" : stage;
            _left.Text = string.Empty;
            return;
        }

        var seconds = (DateTime.UtcNow - _started - job.PausedFor).TotalSeconds;
        if (job.Slots.Any(s => s.Waiting != null)) _timeLeft.Reset();
        else if (!paused) _timeLeft.Sample(seconds, job.LeftBytes);
        _left.Text = paused || job.Cancelled || job.LeftBytes == 0 ? string.Empty
                   : "Time left: " + (LeftText is { } left ? "about " + left : "estimating...");

        var speed = seconds > 0.5 ? (long)(done / seconds) : 0;

        _stats.Text = string.Format(CultureInfo.CurrentCulture,
            "{0} of {1} files - {2} of {3}{4}{5}",
            job.DoneFiles, job.TotalFiles,
            Format.Bytes(done), Format.Bytes(total),
            paused ? " - paused" : speed > 0 ? $" - {Format.Bytes(speed)}/s" : string.Empty,
            job.Workers > 1 && !paused ? $" - {running} running" : string.Empty);
    }

    /// <summary>
    /// Runs on the copying thread before the first byte moves. Windows would only complain
    /// at the file that no longer fits; asking up front saves the half-done copy.
    /// </summary>
    private bool HasRoom(long bytes)
    {
        if (!NetPath.TryGetSpace(NetPath.RootOf(_job.Target), out var free, out _)) return true;
        if (bytes <= free) return true;
        var ui = Ui;
        if (ui.IsDisposed || !ui.IsHandleCreated) return false;

        return (bool)ui.Invoke(new Func<bool>(() =>
            ComeBackAnd(() => MessageBox.Show(this,
                $"This needs {Format.Bytes(bytes)}, but only {Format.Bytes(free)} is free at the destination.\r\n\r\nStart anyway?",
                "Not enough space",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes)));
    }

    private T ComeBackAnd<T>(Func<T> ask)
    {
        ComeBack();
        return ask();
    }

    /// <summary>
    /// Runs on the copying thread, so it has to hop to the UI one. "All" is remembered in
    /// the job, which is what keeps the question from coming back per file.
    /// </summary>
    private Conflict Ask(string target)
    {
        var ui = Ui;
        if (ui.IsDisposed || !ui.IsHandleCreated) return Conflict.Cancel;

        return (Conflict)ui.Invoke(new Func<Conflict>(() =>
        {
            ComeBack();
            using var dialog = new ConflictDialog(target);
            dialog.ShowDialog(this);
            if (dialog.ForAll) _job.RememberChoice(dialog.Choice);
            return dialog.Choice;
        }));
    }
}

/// <summary>The question asked when a file of that name is already at the destination.</summary>
internal sealed class ConflictDialog : ThemedForm
{
    public Conflict Choice { get; private set; } = Conflict.Cancel;

    /// <summary>Ticked means the same answer is used for every remaining file.</summary>
    public bool ForAll => _all.Checked;

    private readonly CheckBox _all = new ThemeCheck();

    public ConflictDialog(string target)
    {
        Text = "File already there";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = MaximizeBox = false;
        ShowIcon = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(520, 170);
        BackColor = Theme.Plane;
        Font = Theme.UiFont;

        var head = new Label
        {
            Text = "This file is already at the destination:",
            ForeColor = Theme.Muted,
            AutoSize = true
        };
        head.SetBounds(14, 16, 0, 0);

        var name = new Label
        {
            Text = target,
            ForeColor = Theme.Ink,
            Font = Theme.UiBold,
            AutoEllipsis = true
        };
        name.SetBounds(14, 40, 492, 20);

        var existing = Describe(target);
        var detail = new Label
        {
            Text = existing,
            ForeColor = Theme.Muted,
            Font = Theme.SmallFont,
            AutoEllipsis = true
        };
        detail.SetBounds(14, 62, 492, 18);

        _all.Text = "Do this for all the rest";
        _all.AutoSize = true;
        _all.FlatStyle = FlatStyle.Flat;
        _all.ForeColor = Theme.Ink;
        _all.BackColor = Theme.Plane;
        _all.SetBounds(14, 92, 0, 0);

        var overwrite = Choose("Overwrite", 190, Conflict.Overwrite);
        var skip = Choose("Skip", 296, Conflict.Skip);
        var cancel = Choose("Cancel", 402, Conflict.Cancel);

        Controls.AddRange(new Control[] { head, name, detail, _all, overwrite, skip, cancel });
        AcceptButton = overwrite;
        CancelButton = cancel;
    }

    private Button Choose(string text, int x, Conflict choice)
    {
        var b = new ThemeButton
        {
            Text = text,
            FlatStyle = FlatStyle.Flat,
            BackColor = Theme.ButtonFace,
            ForeColor = Theme.Ink,
            DialogResult = DialogResult.OK
        };
        b.SetBounds(x, 122, 100, 28);
        b.FlatAppearance.BorderColor = Theme.ButtonEdge;
        b.Click += (_, _) => Choice = choice;
        return b;
    }

    private static string Describe(string path)
    {
        try
        {
            var info = new FileInfo(LongPath.Prefix(path));
            return string.Format(CultureInfo.CurrentCulture, "{0}, {1}",
                Format.Bytes(info.Length), info.LastWriteTime.ToString("yyyy-MM-dd HH:mm"));
        }
        catch
        {
            return string.Empty;
        }
    }
}
