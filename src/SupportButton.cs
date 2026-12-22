using System.Diagnostics;
using System.Drawing.Drawing2D;

namespace MHCommander;

/// <summary>
/// The coffee cup in the toolbar: a flat button that opens the support page in the
/// browser. The cup is drawn here instead of being shipped as a bitmap, so it stays
/// crisp at 125 or 150 % and the .exe carries no extra resource for it. The chrome
/// around it reads <see cref="Theme"/> at paint time, so a mode switch only needs an
/// <see cref="Control.Invalidate()"/>; the cup itself stays brown in both modes.
/// </summary>
internal sealed class SupportButton : Control
{
    /// <summary>The support page. The one place this address is written down.</summary>
    public const string Url = "https://buy.stripe.com/5kQ5kF1CsaMG0M31v1fjG00";

    /// <summary>The tooltip here, and the same line again in the F1 help.</summary>
    public const string Tip = "Buy me a coffee - it keeps these tools free";

    private const string Caption = "Support";

    // warm on purpose: the one spot of colour in an otherwise grey toolbar. What is in
    // the cup is the same brown in both modes - it carries against either button face -
    // and only the outline lightens, the way the rest of the ink does
    private static readonly Color Brew = Color.FromArgb(198, 134, 76);
    private static readonly Color EdgeHot = Color.FromArgb(186, 136, 82);

    private static bool IsDark => Theme.Mode == ThemeMode.Dark;
    private static Color Bean => IsDark ? Color.FromArgb(216, 162, 106) : Color.FromArgb(116, 72, 38);
    private static Color Face => Theme.ButtonFace;
    private static Color FaceHot => IsDark ? Color.FromArgb(52, 45, 38) : Color.FromArgb(253, 246, 237);
    private static Color FaceDown => IsDark ? Color.FromArgb(64, 54, 43) : Color.FromArgb(243, 230, 213);
    private static Color Edge => Theme.ButtonEdge;

    private readonly ToolTip _tip = new();
    private bool _hot;
    private bool _down;

    public SupportButton()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                 | ControlStyles.UserPaint | ControlStyles.ResizeRedraw
                 | ControlStyles.SupportsTransparentBackColor | ControlStyles.Selectable, true);
        BackColor = Color.Transparent;
        Font = Theme.UiFont;
        Cursor = Cursors.Hand;
        Size = new Size(100, 28);

        _tip.SetToolTip(this, Tip);

        // a screen reader has nothing to read off a hand-painted control otherwise
        AccessibleName = Caption;
        AccessibleDescription = Tip;
        AccessibleRole = AccessibleRole.PushButton;
    }

    /// <summary>
    /// False leaves just the cup, for a toolbar with no room to spare for the word. The
    /// tooltip and the F1 help still say what it is.
    /// </summary>
    public bool ShowCaption { get; set; } = true;

    /// <summary>How wide the cup and the caption need it to be at this font and display.</summary>
    public int PreferredWidth =>
        ShowCaption
            ? LogicalToDeviceUnits(9) + CupSize + LogicalToDeviceUnits(7)
              + TextRenderer.MeasureText(Caption, Font).Width + LogicalToDeviceUnits(10)
            : LogicalToDeviceUnits(9) + CupSize + LogicalToDeviceUnits(9);

    private int CupSize => LogicalToDeviceUnits(16);

    // ------------------------------------------------------------------ painting

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var box = new Rectangle(0, 0, Width - 1, Height - 1);
        using (var path = Rounded(box, LogicalToDeviceUnits(4)))
        {
            using var fill = new SolidBrush(_down ? FaceDown : _hot ? FaceHot : Face);
            using var edge = new Pen(_hot || _down ? EdgeHot : Edge);
            g.FillPath(fill, path);
            g.DrawPath(edge, path);
        }

        if (Focused)
        {
            using var focus = new Pen(EdgeHot) { DashStyle = DashStyle.Dot };
            int i = LogicalToDeviceUnits(3);
            g.DrawRectangle(focus, i, i, Width - 1 - 2 * i, Height - 1 - 2 * i);
        }

        // the cup keeps a little air above and below whatever the row height turns out to be
        int cup = Math.Max(LogicalToDeviceUnits(10), Math.Min(CupSize, Height - LogicalToDeviceUnits(6)));
        float left = ShowCaption ? LogicalToDeviceUnits(9) : (Width - cup) / 2f;
        DrawCup(g, new RectangleF(left, (Height - cup) / 2f, cup, cup));

        if (!ShowCaption) return;

        int textLeft = (int)left + cup + LogicalToDeviceUnits(7);
        var text = new Rectangle(textLeft, 0, Math.Max(0, Width - textLeft - LogicalToDeviceUnits(6)), Height);
        TextRenderer.DrawText(g, Caption, Font, text, Theme.Ink,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }

    /// <summary>A cup of coffee on a saucer, drawn to fill <paramref name="r"/>.</summary>
    private static void DrawCup(Graphics g, RectangleF r)
    {
        PointF P(float nx, float ny) => new(r.X + nx * r.Width, r.Y + ny * r.Height);

        // the stroke follows the size, so the cup does not turn into a blot when small
        using var ink = new Pen(Bean, Math.Max(1.1f, r.Width / 13f))
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };

        // the body: two sides tapering inwards, a rounded bottom, the rim closing it
        using var cup = new GraphicsPath();
        cup.AddLine(P(0.09f, 0.34f), P(0.16f, 0.70f));
        cup.AddBezier(P(0.16f, 0.70f), P(0.19f, 0.83f), P(0.27f, 0.86f), P(0.37f, 0.86f));
        cup.AddBezier(P(0.37f, 0.86f), P(0.47f, 0.86f), P(0.55f, 0.83f), P(0.58f, 0.70f));
        cup.AddLine(P(0.58f, 0.70f), P(0.65f, 0.34f));
        cup.CloseFigure();

        using (var brew = new SolidBrush(Brew)) g.FillPath(brew, cup);
        g.DrawPath(ink, cup);

        g.DrawBezier(ink, P(0.66f, 0.42f), P(0.88f, 0.42f), P(0.89f, 0.66f), P(0.61f, 0.66f));   // the handle
        g.DrawLine(ink, P(0.02f, 0.96f), P(0.72f, 0.96f));                                       // the saucer

        // two wisps of steam, so it reads as a hot drink rather than a bucket
        g.DrawBezier(ink, P(0.24f, 0.26f), P(0.17f, 0.17f), P(0.31f, 0.11f), P(0.24f, 0.01f));
        g.DrawBezier(ink, P(0.45f, 0.26f), P(0.38f, 0.17f), P(0.52f, 0.11f), P(0.45f, 0.01f));
    }

    private static GraphicsPath Rounded(Rectangle r, int radius)
    {
        var path = new GraphicsPath();
        int d = Math.Max(2, radius * 2);
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    // ------------------------------------------------------------------ behaviour

    protected override void OnMouseEnter(EventArgs e) { _hot = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hot = _down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left) { _down = true; Focus(); Invalidate(); }
        base.OnMouseDown(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        _down = false;
        Invalidate();
        base.OnMouseUp(e);
    }

    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        OpenPage(this);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        // Space and Enter do what a real button would do with them
        if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
        {
            e.Handled = true;
            OpenPage(this);
        }

        base.OnKeyDown(e);
    }

    /// <summary>Keeps Space and Enter here instead of handing them to the form.</summary>
    protected override bool IsInputKey(Keys keyData) =>
        keyData == Keys.Space || keyData == Keys.Enter || base.IsInputKey(keyData);

    /// <summary>
    /// Hands the support page to whatever the machine uses for http. Static, because the
    /// link at the bottom of the F1 help leads to the same page and must behave the same.
    /// </summary>
    public static void OpenPage(IWin32Window? owner)
    {
        try
        {
            Process.Start(new ProcessStartInfo(Url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            // no browser, or the shell refused it - hand the address over rather than
            // let the click do nothing at all
            try { Clipboard.SetText(Url); } catch { /* a locked clipboard is not worth a second message */ }

            var message = "The browser could not be opened (" + ex.Message + ")." + Environment.NewLine + Environment.NewLine
                        + "The address is on the clipboard:" + Environment.NewLine + Url;

            if (owner != null)
                MessageBox.Show(owner, message, Caption, MessageBoxButtons.OK, MessageBoxIcon.Information);
            else
                MessageBox.Show(message, Caption, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _tip.Dispose();
        base.Dispose(disposing);
    }
}
