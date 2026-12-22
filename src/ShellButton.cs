using System.Drawing.Drawing2D;

namespace MHCommander;

/// <summary>
/// The small PowerShell tile at the right end of the command line: a click opens an
/// elevated PowerShell in the active panel's folder. Drawn here (a blue tile with the
/// prompt mark ">_") rather than shipped as a bitmap, so it stays crisp at 125 and 150 %.
/// Docked to the right of its row; it makes itself as wide as the row is high, plus the
/// gap that keeps it off the edit box.
/// </summary>
internal sealed class ShellButton : Control
{
    public const string Tip = "PowerShell as administrator, in the active folder";

    private readonly ToolTip _tip = new();
    private bool _hot;
    private bool _down;

    public ShellButton()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                 | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);   // the focus stays in the list or the command line
        Cursor = Cursors.Hand;
        Dock = DockStyle.Right;
        TabStop = false;
        _tip.SetToolTip(this, Tip);

        AccessibleName = "PowerShell as administrator";
        AccessibleDescription = Tip;
        AccessibleRole = AccessibleRole.PushButton;
    }

    private int Gap => LogicalToDeviceUnits(6);

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        // square tile + gap; the dock gives the height, the width follows it
        var wanted = Height + Gap;
        if (Height > 0 && Width != wanted) Width = wanted;
    }

    protected override void OnMouseEnter(EventArgs e) { _hot = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hot = _down = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left) { _down = true; Invalidate(); }
        base.OnMouseDown(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (_down) { _down = false; Invalidate(); }
        base.OnMouseUp(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Plane);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var side = Math.Min(Height, Width - Gap) - 1;
        if (side < 6) return;
        var tile = new Rectangle(Width - side - 1, (Height - side) / 2, side, side);
        var radius = Math.Max(2, side / 5);

        using (var path = Rounded(tile, radius))
        {
            using var face = new SolidBrush(_down ? Theme.ShellTileDown : _hot ? Theme.ShellTileHot : Theme.ShellTile);
            g.FillPath(face, path);
            using var edge = new Pen(_hot ? Theme.Accent : Theme.ButtonEdge);
            g.DrawPath(edge, path);
        }

        // the prompt mark: a chevron and an underscore
        var unit = side / 10f;
        using var ink = new Pen(Theme.ShellInk, Math.Max(1.5f, unit * 1.3f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        float x = tile.X, y = tile.Y;
        g.DrawLines(ink, new[]
        {
            new PointF(x + unit * 2.6f, y + unit * 3.0f),
            new PointF(x + unit * 5.2f, y + unit * 5.0f),
            new PointF(x + unit * 2.6f, y + unit * 7.0f)
        });
        g.DrawLine(ink, x + unit * 5.6f, y + unit * 7.2f, x + unit * 7.8f, y + unit * 7.2f);
    }

    private static GraphicsPath Rounded(Rectangle r, int radius)
    {
        var d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _tip.Dispose();
        base.Dispose(disposing);
    }
}
