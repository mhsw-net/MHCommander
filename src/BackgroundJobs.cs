using System.Globalization;

namespace MHCommander;

/// <summary>
/// What runs in the background, one row per job: what it is, how far it got, a bar, and
/// Stop (a delete) or Pause and Show (a copy or move - its own window has Cancel;
/// one waiting in the queue has Start now in place of Pause). Opened by a click
/// on the progress in the status line when more than one job runs. Modeless, refreshed
/// twice a second from the counters; a finished job drops out, and with nothing left the
/// window says so.
/// </summary>
internal sealed class BackgroundJobsForm : ThemedForm
{
    private readonly Func<IReadOnlyList<ProgressForm>> _copies;
    private readonly Func<IReadOnlyList<DeleteJob>> _deletes;
    private readonly Action<ProgressForm> _show;
    private readonly Panel _rows = new();
    private readonly Label _empty = new();
    private readonly System.Windows.Forms.Timer _tick = new() { Interval = 500 };
    private readonly List<Row> _shown = new();

    private sealed class Row
    {
        public object Job = null!;
        public Label Title = null!;
        public Label Detail = null!;
        public ThinBar Bar = null!;
        public Button Action = null!;
        public Button? Pause;   // a copy, move or pack; a delete has none
    }

    private const int RowHeight = 64;

    public BackgroundJobsForm(Func<IReadOnlyList<ProgressForm>> copies, Func<IReadOnlyList<DeleteJob>> deletes,
                              Action<ProgressForm> show)
    {
        _copies = copies;
        _deletes = deletes;
        _show = show;

        Text = "Background jobs";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = MaximizeBox = false;
        ShowIcon = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(684, 120);
        BackColor = Theme.Plane;
        Font = Theme.UiFont;
        KeyPreview = true;

        _rows.SetBounds(0, 8, 684, 60);
        _empty.Text = "Nothing is running in the background.";
        _empty.ForeColor = Theme.Muted;
        _empty.AutoSize = true;
        _empty.SetBounds(16, 20, 0, 0);
        _empty.Visible = false;

        var close = new ThemeButton { Text = "Close", DialogResult = DialogResult.Cancel };
        close.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        close.SetBounds(582, 80, 88, 28);
        close.Click += (_, _) => Close();
        CancelButton = close;

        Controls.AddRange(new Control[] { _rows, _empty, close });
        _tick.Tick += (_, _) => Refresh(false);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Refresh(true);
        _tick.Start();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _tick.Dispose();
        base.Dispose(disposing);
    }

    /// <summary>Rebuilds the rows when the set of jobs changed, otherwise only updates them.</summary>
    private void Refresh(bool force)
    {
        var jobs = _copies().Where(p => !p.Finished && !p.IsDisposed).Cast<object>()
            .Concat(_deletes()).ToList();

        if (force || jobs.Count != _shown.Count || jobs.Where((j, i) => !ReferenceEquals(j, _shown[i].Job)).Any())
            Rebuild(jobs);

        foreach (var row in _shown) Update(row);
        // the empty row panel would sit on top of the message
        _rows.Visible = _shown.Count > 0;
        _empty.Visible = _shown.Count == 0;
    }

    private void Rebuild(List<object> jobs)
    {
        _rows.SuspendLayout();
        foreach (Control c in _rows.Controls.Cast<Control>().ToList()) c.Dispose();
        _rows.Controls.Clear();
        _shown.Clear();

        var y = 0;
        foreach (var job in jobs)
        {
            var row = new Row
            {
                Job = job,
                Title = new Label { ForeColor = Theme.Ink, Font = Theme.UiBold, AutoEllipsis = true },
                Detail = new Label { ForeColor = Theme.Muted, Font = Theme.SmallFont, AutoEllipsis = true },
                Bar = new ThinBar { Maximum = 100, BarHeight = 6 },
                Action = new ThemeButton()
            };
            row.Title.SetBounds(16, y + 4, 440, 20);
            row.Detail.SetBounds(16, y + 24, 440, 18);
            row.Bar.SetBounds(16, y + 44, 440, 12);
            row.Action.SetBounds(574, y + 14, 96, 28);

            if (job is DeleteJob delete)
            {
                row.Action.Text = "Stop";
                row.Action.Click += (_, _) => { delete.Cancel(); Update(row); };
            }
            else if (job is ProgressForm copy)
            {
                row.Action.Text = "Show";
                row.Action.Click += (_, _) => _show(copy);
                row.Pause = new ThemeButton { Text = "Pause" };
                row.Pause.SetBounds(470, y + 14, 96, 28);
                row.Pause.Click += (_, _) => { copy.TogglePause(); Update(row); };
            }

            _rows.Controls.AddRange(new Control[] { row.Title, row.Detail, row.Bar });
            if (row.Pause != null) _rows.Controls.Add(row.Pause);
            _rows.Controls.Add(row.Action);
            _shown.Add(row);
            y += RowHeight;
        }

        var height = Math.Max(1, jobs.Count) * RowHeight;
        _rows.Height = height;
        ClientSize = new Size(ClientSize.Width, height + 60);
        _rows.ResumeLayout();
    }

    private static void Update(Row row)
    {
        var culture = CultureInfo.CurrentCulture;
        if (row.Job is DeleteJob d)
        {
            var how = d.ToRecycleBin ? "to the recycle bin" : "permanently";
            row.Title.Text = $"Deleting {d.What} {how}";
            var percent = d.TotalFiles > 0 ? (int)Math.Min(100, d.DoneFiles * 100 / d.TotalFiles) : 0;
            if (d.Cancelled)
            {
                row.Detail.Text = "Stopping...";
                row.Bar.Marquee = true;
                row.Action.Enabled = false;
            }
            else if (d.Counting)
            {
                row.Detail.Text = string.Format(culture, "Counting files... {0:N0}", d.FoundFiles);
                row.Bar.Marquee = true;
            }
            else if (d.InShell)
            {
                row.Detail.Text = string.Format(culture, "{0} % - item {1} of {2} to the recycle bin",
                    percent, Math.Min(d.DoneItems + 1, d.TotalItems), d.TotalItems);
                row.Bar.Marquee = true;
            }
            else
            {
                row.Detail.Text = string.Format(culture, "{0} % - {1:N0} of {2:N0} files{3}{4}",
                    percent, Math.Min(d.DoneFiles, d.TotalFiles), d.TotalFiles,
                    d.Parallel ? " - quick parallel, 8 at once" : string.Empty,
                    d.ErrorCount > 0 ? string.Format(culture, " - {0:N0} could not be deleted", d.ErrorCount) : string.Empty);
                row.Bar.Marquee = false;
                row.Bar.Value = percent;
            }
            row.Detail.ForeColor = d.ErrorCount > 0 ? Theme.Alarm : Theme.Muted;
        }
        else if (row.Job is ProgressForm p)
        {
            var job = p.Job;
            row.Title.Text = job.Archive != null ? $"{job.Verb} into {job.Archive}" : $"{job.Verb} to {job.Target}";
            var percent = job.TotalBytes > 0 ? (int)Math.Min(100, job.DoneBytes * 100 / job.TotalBytes) : 0;
            var paused = job.Paused;
            if (row.Pause != null)
            {
                row.Pause.Text = p.PauseText;
                row.Pause.Enabled = !job.Cancelled;
            }
            if (p.Queued)
            {
                row.Detail.Text = "In the queue - starts when no other copying is running";
                row.Bar.Marquee = false;
                row.Bar.Value = 0;
            }
            else if (job.Stage is { } stage)
            {
                row.Detail.Text = paused ? "Paused - " + stage : stage;
                row.Bar.Marquee = !paused;
            }
            else
            {
                row.Detail.Text = string.Format(culture, "{5}{0} % - {1:N0} of {2:N0} files - {3} of {4}{6}",
                    percent, job.DoneFiles, job.TotalFiles, Format.Bytes(job.DoneBytes), Format.Bytes(job.TotalBytes),
                    paused ? "Paused - " : string.Empty,
                    p.LeftText is { } left ? $" - {left} left" : string.Empty);
                row.Bar.Marquee = false;
                row.Bar.Value = percent;
            }
        }
    }
}
