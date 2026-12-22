namespace MHCommander;

/// <summary>How a copy, move or pack sets off: in its window, behind the status line, or after the others.</summary>
internal enum JobStart { Window, Background, Queue }

/// <summary>
/// F5 and F6 - where to, and how. The target is a plain text box, so a UNC path can be
/// typed in the same way as in the path bar, and for a single item a name that is not
/// there yet renames it.
/// </summary>
internal sealed class CopyDialog : ThemedForm
{
    private readonly TextBox _box = new();
    private readonly CheckBox _parallel = new ThemeCheck();

    public string Target => _box.Text.Trim().Trim('"');

    /// <summary>Several files at a time - the win is on a share or a stick, not on one local disk.</summary>
    /// Not _parallel.Visible: that is read after ShowDialog, when the hidden dialog makes
    /// every control report false - Parallel then never reached the copy at all.
    public bool Parallel => _parallelOffered && _parallel.Checked;

    /// <summary>Whether the box is shown - not for one archive, not for a phone or camera.</summary>
    private readonly bool _parallelOffered;

    /// <summary>
    /// Background (F2): the job starts without its window, watched from the status line.
    /// Queue (F3): the same, but only once no other copying runs.
    /// </summary>
    public JobStart Start { get; private set; }

    private readonly Button _backgroundButton;
    private readonly Button _queueButton;

    /// <summary>
    /// Alt+F5 asks the same way: where the ZIP file goes, under which name. Parallel has
    /// no meaning for one archive, so a line about what goes in takes its place.
    /// </summary>
    public static CopyDialog ForPacking(int count, string what, string archive) =>
        new(count, what, archive, false, false, pack: true);

    /// <param name="device">A phone or camera on either side: the shell's engine does the copying, one
    /// file at a time with its own progress window - no Parallel, no Background, no Queue.</param>
    public CopyDialog(int count, string what, string target, bool parallelByDefault, bool move, bool pack = false,
                      bool device = false)
    {
        var verb = pack ? "Pack" : move ? "Move" : "Copy";
        Text = verb;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = MaximizeBox = false;
        ShowIcon = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(520, 172);
        BackColor = Theme.Plane;
        Font = Theme.UiFont;

        var label = new Label
        {
            Text = pack
                ? (count == 1 ? $"Pack {what} into the ZIP file:" : $"Pack {count} items into the ZIP file:")
                : count == 1 ? $"{verb} {what} to:" : $"{verb} {count} items to:",
            ForeColor = Theme.Muted,
            AutoSize = true
        };
        label.SetBounds(14, 16, 0, 0);

        _box.Text = target;
        _box.SetBounds(14, 40, 492, 24);
        _box.BackColor = Theme.ButtonFace;
        _box.ForeColor = Theme.Ink;
        _box.BorderStyle = BorderStyle.FixedSingle;
        _box.AutoCompleteMode = AutoCompleteMode.Suggest;
        _box.AutoCompleteSource = pack ? AutoCompleteSource.FileSystem : AutoCompleteSource.FileSystemDirectories;

        _parallelOffered = !pack && !device;
        _parallel.Visible = _parallelOffered;
        var note = new Label
        {
            Text = device
                ? "A phone or camera: Windows copies one file at a time and shows its own progress window."
                : "Folders go in with everything under them. Photos, videos and archives are stored as they are.",
            ForeColor = Theme.Muted,
            Font = Theme.SmallFont,
            AutoEllipsis = true,
            Visible = pack || device
        };
        note.SetBounds(14, 78, 492, 18);

        _parallel.Text = move
            ? "Parallel - move several files at once (only matters across disks)"
            : "Parallel - copy several files at once (faster on a network share or a stick)";
        _parallel.Checked = parallelByDefault;
        _parallel.AutoSize = true;
        _parallel.FlatStyle = FlatStyle.Flat;
        _parallel.ForeColor = Theme.Ink;
        _parallel.BackColor = Theme.Plane;
        _parallel.SetBounds(14, 76, 0, 0);

        // Background starts the job straight into the background - no progress window at
        // all, the status line shows how far it is. Queue does too, after the jobs before it.
        _queueButton = new ThemeButton { Text = "F3 Queue", KeyCap = true, DialogResult = DialogResult.OK };
        _queueButton.SetBounds(76, 124, 100, 28);
        _queueButton.Click += (_, _) => Start = JobStart.Queue;
        _queueButton.Visible = !device;
        _backgroundButton = new ThemeButton { Text = "F2 Background", KeyCap = true, DialogResult = DialogResult.OK };
        _backgroundButton.SetBounds(186, 124, 132, 28);
        _backgroundButton.Click += (_, _) => Start = JobStart.Background;
        _backgroundButton.Visible = !device;
        var ok = new ThemeButton { Text = verb, DialogResult = DialogResult.OK };
        ok.SetBounds(328, 124, 84, 28);
        var cancel = new ThemeButton { Text = "Cancel", DialogResult = DialogResult.Cancel };
        cancel.SetBounds(422, 124, 84, 28);

        Controls.AddRange(new Control[] { label, _box, _parallel, note, _queueButton, _backgroundButton, ok, cancel });
        AcceptButton = ok;
        CancelButton = cancel;
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _box.Focus();
        _box.SelectAll();
    }

    /// <summary>F2 and F3 - the same as the Background and Queue buttons, from the keyboard.</summary>
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.F2) { _backgroundButton.PerformClick(); return true; }
        if (keyData == Keys.F3) { _queueButton.PerformClick(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}
