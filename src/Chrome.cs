using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace MHCommander;

/// <summary>
/// The parts of the look the system draws, put into the theme: the window frame through
/// DWM (dark title bar, round corners, accent border) and the system theme of a combo box.
/// Nothing here is drawn by hand; an older Windows that does not know an attribute
/// simply ignores it, which is the worst that can happen.
/// </summary>
internal static class Chrome
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE_OLD = 19;   // Windows 10 before 20H1
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;       // Windows 11
    private const int DWMWA_BORDER_COLOR = 34;                   // Windows 11
    private const int DWMWA_CLOAK = 13;                          // Windows 8+
    private const int DWMWCP_ROUND = 2;
    private const int DWMWA_COLOR_DEFAULT = unchecked((int)0xFFFFFFFF);

    /// <summary>
    /// Title bar in the mode, round corners, and in dark mode a thin accent border - the
    /// quiet version of a glow. Called when a window gets its handle and on a mode switch.
    /// </summary>
    public static void Apply(Form form)
    {
        if (!form.IsHandleCreated) return;
        var h = form.Handle;
        var dark = Theme.Mode == ThemeMode.Dark ? 1 : 0;
        if (DwmSetWindowAttribute(h, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, 4) != 0)
            DwmSetWindowAttribute(h, DWMWA_USE_IMMERSIVE_DARK_MODE_OLD, ref dark, 4);

        var corner = DWMWCP_ROUND;
        DwmSetWindowAttribute(h, DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, 4);

        // COLORREF is 0x00BBGGRR
        var a = Theme.Accent;
        var border = Theme.Mode == ThemeMode.Dark ? a.R | (a.G << 8) | (a.B << 16) : DWMWA_COLOR_DEFAULT;
        DwmSetWindowAttribute(h, DWMWA_BORDER_COLOR, ref border, 4);
    }

    /// <summary>
    /// Hides a shown window from the screen while it keeps working: it is laid out and
    /// painted as usual, the compositor just does not put it up. Used at startup so the
    /// window appears in one piece instead of control by control.
    /// </summary>
    public static void Cloak(Form form, bool cloak)
    {
        if (!form.IsHandleCreated) return;
        var value = cloak ? 1 : 0;
        DwmSetWindowAttribute(form.Handle, DWMWA_CLOAK, ref value, 4);
    }

    /// <summary>
    /// A drop-down list in the system's own dark theme. The flat WinForms combo keeps a
    /// light edge and arrow whatever its colours; the standard one drawn by DarkMode_CFD
    /// (the theme of the file dialogs) is dark all through. Light mode gets the default back.
    /// </summary>
    public static void ThemeCombo(ComboBox combo)
    {
        combo.FlatStyle = FlatStyle.Standard;
        combo.HandleCreated += (_, _) => ApplyCombo(combo);
        ApplyCombo(combo);
    }

    public static void ApplyCombo(ComboBox combo)
    {
        if (combo.IsHandleCreated)
            SetWindowTheme(combo.Handle, Theme.Mode == ThemeMode.Dark ? "DarkMode_CFD" : null, null);
    }

    /// <summary>
    /// Dark scrollbars for a text box in dark mode (DarkMode_Explorer, Windows 10 1809+;
    /// older systems keep the light ones). Light mode gets the default theme.
    /// </summary>
    public static void ThemeScrollBars(Control box)
    {
        void Apply() => SetWindowTheme(box.Handle, Theme.Mode == ThemeMode.Dark ? "DarkMode_Explorer" : null, null);
        box.HandleCreated += (_, _) => Apply();
        if (box.IsHandleCreated) Apply();
    }

    /// <summary>
    /// Width of a vertical scrollbar at the DPI of the control's window.
    /// SystemInformation.VerticalScrollBarWidth is the 96 dpi value on .NET Framework -
    /// 17 px where the bar is really 21 at 125 % - and columns laid out with it overflow.
    /// </summary>
    public static int ScrollBarWidth(Control control)
    {
        try
        {
            if (control.IsHandleCreated)
            {
                var dpi = GetDpiForWindow(control.Handle);
                if (dpi > 0) return GetSystemMetricsForDpi(2 /* SM_CXVSCROLL */, dpi);
            }
        }
        catch (EntryPointNotFoundException) { /* before Windows 10 1607 */ }
        return SystemInformation.VerticalScrollBarWidth;
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetricsForDpi(int index, uint dpi);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr hwnd, string? appName, string? idList);
}

/// <summary>
/// Every dialog derives from this, so its frame follows the theme without each one
/// having to remember. Dialogs open fresh, so the mode they are born in is the one they keep.
/// </summary>
internal class ThemedForm : Form
{
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Chrome.Apply(this);
    }
}

/// <summary>
/// The house button: rounded corners, a lighter face and an accent edge under the
/// pointer, the accent edge also on the button Enter presses. Colours are read from
/// <see cref="Theme"/> on every paint, so a mode switch needs only a repaint.
///
/// With <see cref="KeyCap"/> a text like "F5 Copy" is drawn as a key and a name - the
/// key in the accent, the way the function key bar of a commander reads.
///
/// It sizes itself from its text plus <see cref="Control.Padding"/>, measured in the
/// font on screen, never from pixels - so it stays small without clipping at 150 %.
/// </summary>
internal sealed class ThemeButton : Button
{
    private bool _hover;
    private bool _pressed;

    public ThemeButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        FlatStyle = FlatStyle.Flat;   // keeps the base from drawing a system face under ours
        Padding = new Padding(10, 3, 10, 3);
    }

    /// <summary>Draw the first word as a function key ("F5") and the rest as its name.</summary>
    public bool KeyCap { get; set; }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left) { _pressed = true; Invalidate(); }
        base.OnMouseDown(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        _pressed = false;
        Invalidate();
        base.OnMouseUp(e);
    }

    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

    public override Size GetPreferredSize(Size proposed)
    {
        var text = MeasureText();
        return new Size(text.Width + Padding.Horizontal, text.Height + Padding.Vertical);
    }

    private (string Key, string Name) Split()
    {
        if (!KeyCap) return (string.Empty, Text);
        var space = Text.IndexOf(' ');
        return space > 0 ? (Text.Substring(0, space), Text.Substring(space + 1)) : (Text, string.Empty);
    }

    private Font KeyFont => Theme.UiBold;
    private int KeyGap => LogicalToDeviceUnits(3);

    private Size MeasureText()
    {
        const TextFormatFlags flags = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
        var (key, name) = Split();
        var nameSize = TextRenderer.MeasureText(name.Length > 0 ? name : "Xg", Font, Size.Empty, flags);
        if (key.Length == 0) return new Size(name.Length > 0 ? nameSize.Width : 0, nameSize.Height);
        var keySize = TextRenderer.MeasureText(key, KeyFont, Size.Empty, flags);
        var gap = name.Length > 0 ? KeyGap : 0;
        return new Size(keySize.Width + gap + (name.Length > 0 ? nameSize.Width : 0), Math.Max(keySize.Height, nameSize.Height));
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }   // all of it is done in OnPaint

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Plane);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var face = !Enabled ? Theme.ButtonFace
                 : _pressed ? Theme.CursorFill
                 : _hover ? Theme.ButtonHover
                 : Theme.ButtonFace;
        var edge = Enabled && (_hover || IsDefault || (Focused && ShowFocusCues)) ? Theme.Accent : Theme.ButtonEdge;

        var r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        using (var path = ThinBar.Rounded(r, LogicalToDeviceUnits(5)))
        {
            using (var fill = new SolidBrush(face)) g.FillPath(fill, path);
            using (var pen = new Pen(edge)) g.DrawPath(pen, path);
        }

        const TextFormatFlags flags = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine |
                                      TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis;
        var ink = Enabled ? Theme.Ink : Theme.Muted;
        var (key, name) = Split();
        var size = MeasureText();
        var x = Math.Max(Padding.Left, (Width - size.Width) / 2);
        var box = new Rectangle(x, 0, Width - x, Height);

        if (key.Length > 0)
        {
            TextRenderer.DrawText(g, key, KeyFont, box, Enabled ? Theme.Accent : Theme.Muted, flags);
            var shift = TextRenderer.MeasureText(key, KeyFont, Size.Empty, flags).Width + KeyGap;
            box = new Rectangle(box.X + shift, 0, Math.Max(0, box.Width - shift - Padding.Right), Height);
        }
        if (name.Length > 0) TextRenderer.DrawText(g, name, Font, box, ink, flags);
    }
}

/// <summary>
/// A thin progress bar in the accent colour. The system one is green on light grey
/// whatever the theme, which in the dark window is the loudest thing on screen.
/// </summary>
internal sealed class ThinBar : Control
{
    private int _value;

    public ThinBar()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
    }

    public int Maximum { get; set; } = 100;

    /// <summary>Thickness of the bar in logical pixels, centred in the control; 0 fills its height.</summary>
    public int BarHeight { get; set; }

    private System.Windows.Forms.Timer? _marqueeTimer;
    private float _phase;

    /// <summary>
    /// Busy with no measure yet - counting files, or one item with the shell. A segment
    /// runs back and forth instead of a fill, so the bar never just sits at 0 %.
    /// </summary>
    public bool Marquee
    {
        get => _marqueeTimer?.Enabled == true;
        set
        {
            if (value == Marquee) return;
            if (value)
            {
                _marqueeTimer ??= new System.Windows.Forms.Timer { Interval = 40 };
                _marqueeTimer.Tick -= OnMarquee;
                _marqueeTimer.Tick += OnMarquee;
                _marqueeTimer.Start();
            }
            else
            {
                _marqueeTimer?.Stop();
            }
            Invalidate();
        }
    }

    private void OnMarquee(object? sender, EventArgs e)
    {
        _phase = (_phase + 0.018f) % 2f;   // 0..1 there, 1..2 back - about two seconds a round trip
        Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _marqueeTimer?.Dispose();
        base.Dispose(disposing);
    }

    public int Value
    {
        get => _value;
        set
        {
            var v = Math.Max(0, Math.Min(value, Maximum));
            if (v == _value) return;
            _value = v;
            Invalidate();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Plane);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var h = BarHeight > 0 ? Math.Min(Height, LogicalToDeviceUnits(BarHeight)) : Height;
        var r = new RectangleF(0.5f, (Height - h) / 2f + 0.5f, Width - 1f, h - 1f);
        using (var track = Rounded(r, r.Height / 2))
        using (var brush = new SolidBrush(Theme.SurfaceLine))
            g.FillPath(brush, track);

        if (Marquee)
        {
            var span = r.Width * 0.28f;
            var t = _phase <= 1f ? _phase : 2f - _phase;          // ping-pong
            var eased = t * t * (3f - 2f * t);                    // slow at the ends, like the system one
            var run = new RectangleF(r.X + (r.Width - span) * eased, r.Y, span, r.Height);
            using var runPath = Rounded(run, r.Height / 2);
            using var runBrush = new SolidBrush(Theme.Accent);
            g.FillPath(runBrush, runPath);
            return;
        }

        if (Maximum <= 0 || _value <= 0) return;
        var fill = new RectangleF(r.X, r.Y, Math.Max(r.Height, r.Width * _value / Maximum), r.Height);
        using var path = Rounded(fill, r.Height / 2);
        using var accent = new LinearGradientBrush(fill, Lighter(Theme.Accent, 0.25f), Theme.Accent, LinearGradientMode.Horizontal);
        g.FillPath(accent, path);
    }

    internal static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        var p = new GraphicsPath();
        if (d <= 0.5f) { p.AddRectangle(r); return p; }
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    private static Color Lighter(Color c, float by) =>
        Color.FromArgb(c.A, c.R + (int)((255 - c.R) * by), c.G + (int)((255 - c.G) * by), c.B + (int)((255 - c.B) * by));
}

/// <summary>
/// A check box drawn in the theme - the system one keeps its light box in dark mode.
/// A rounded square, filled with the accent and a white tick when checked. Colours are
/// read on every paint, so a mode switch needs only a repaint.
/// </summary>
internal sealed class ThemeCheck : CheckBox
{
    private bool _hover;

    public ThemeCheck()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnCheckedChanged(EventArgs e) { Invalidate(); base.OnCheckedChanged(e); }

    public override Size GetPreferredSize(Size proposed)
    {
        var text = TextRenderer.MeasureText(Text, Font);
        return new Size(Box + Gap + text.Width, Math.Max(Box, text.Height) + LogicalToDeviceUnits(4));
    }

    private int Box => LogicalToDeviceUnits(15);
    private int Gap => LogicalToDeviceUnits(6);

    protected override void OnPaintBackground(PaintEventArgs e) { }   // all of it is done in OnPaint

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Plane);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var r = new RectangleF(0.5f, (Height - Box) / 2f + 0.5f, Box - 1f, Box - 1f);
        using (var path = ThinBar.Rounded(r, LogicalToDeviceUnits(3)))
        {
            using var fill = new SolidBrush(Checked ? Theme.Accent : Theme.ButtonFace);
            g.FillPath(fill, path);
            if (!Checked)
            {
                using var edge = new Pen(_hover || Focused ? Theme.Accent : Theme.ButtonEdge);
                g.DrawPath(edge, path);
            }
        }

        if (Checked)
        {
            using var tick = new Pen(Color.White, LogicalToDeviceUnits(2))
            {
                StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round
            };
            g.DrawLines(tick, new[]
            {
                new PointF(r.X + r.Width * 0.24f, r.Y + r.Height * 0.52f),
                new PointF(r.X + r.Width * 0.43f, r.Y + r.Height * 0.70f),
                new PointF(r.X + r.Width * 0.77f, r.Y + r.Height * 0.32f)
            });
        }

        var text = new Rectangle(Box + Gap, 0, Width - Box - Gap, Height);
        TextRenderer.DrawText(g, Text, Font, text, Enabled ? Theme.Ink : Theme.Muted,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix);
    }
}
