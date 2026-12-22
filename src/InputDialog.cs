namespace MHCommander;

/// <summary>A one-line prompt in the house style - used by F7 and later by rename.</summary>
internal sealed class InputDialog : ThemedForm
{
    private readonly TextBox _box = new();

    public string Value => _box.Text.Trim();

    public InputDialog(string title, string prompt, string initial = "")
    {
        Text = title;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = MaximizeBox = false;
        ShowIcon = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(460, 132);
        BackColor = Theme.Plane;
        Font = Theme.UiFont;

        var label = new Label
        {
            Text = prompt,
            ForeColor = Theme.Muted,
            AutoSize = true
        };
        label.SetBounds(14, 16, 0, 0);

        _box.Text = initial;
        _box.SetBounds(14, 40, 432, 24);
        _box.BackColor = Theme.ButtonFace;
        _box.ForeColor = Theme.Ink;
        _box.BorderStyle = BorderStyle.FixedSingle;

        var ok = new ThemeButton { Text = "OK", DialogResult = DialogResult.OK };
        ok.SetBounds(268, 84, 84, 28);
        var cancel = new ThemeButton { Text = "Cancel", DialogResult = DialogResult.Cancel };
        cancel.SetBounds(362, 84, 84, 28);

        Controls.AddRange(new Control[] { label, _box, ok, cancel });
        AcceptButton = ok;
        CancelButton = cancel;
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _box.Focus();
        _box.SelectAll();
    }
}
