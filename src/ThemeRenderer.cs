namespace MHCommander;

/// <summary>
/// Paints a ToolStrip menu in the house palette. The stock renderer takes its colours
/// from the system, which in the dark theme puts a white menu on a black window. Every
/// colour is read from <see cref="Theme"/> at paint time, so a mode switch needs nothing.
/// </summary>
internal sealed class ThemeRenderer : ToolStripProfessionalRenderer
{
    public ThemeRenderer() : base(new Palette())
    {
        RoundedEdges = false;
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = e.Item.Enabled ? Theme.Ink : Theme.Muted;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected || !e.Item.Enabled) return;   // the plain background shows through
        using var brush = new SolidBrush(Theme.CursorFill);
        var r = new Rectangle(Point.Empty, e.Item.Size);
        e.Graphics.FillRectangle(brush, r);
    }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        using var brush = new SolidBrush(Theme.ButtonFace);
        e.Graphics.FillRectangle(brush, e.AffectedBounds);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        using var pen = new Pen(Theme.ButtonEdge);
        var r = e.AffectedBounds;
        e.Graphics.DrawRectangle(pen, r.X, r.Y, r.Width - 1, r.Height - 1);
    }

    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
    {
        // no separate image gutter - the menu is text only
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        using var pen = new Pen(Theme.ButtonEdge);
        var y = e.Item.Height / 2;
        e.Graphics.DrawLine(pen, 8, y, e.Item.Width - 8, y);
    }

    /// <summary>The colour table only has to keep the base class from painting gradients.</summary>
    private sealed class Palette : ProfessionalColorTable
    {
        public override Color MenuBorder => Theme.ButtonEdge;
        public override Color MenuItemBorder => Theme.CursorFill;
        public override Color MenuItemSelected => Theme.CursorFill;
        public override Color ToolStripDropDownBackground => Theme.ButtonFace;
        public override Color ImageMarginGradientBegin => Theme.ButtonFace;
        public override Color ImageMarginGradientMiddle => Theme.ButtonFace;
        public override Color ImageMarginGradientEnd => Theme.ButtonFace;
    }
}
