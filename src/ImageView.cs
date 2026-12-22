using System.Drawing.Drawing2D;

namespace MHCommander;

/// <summary>
/// The picture in the F3 viewer: shrunk to fit the window and centred, never enlarged
/// past its own size (a 16 px icon blown up to the window is a blur, not a look at it).
/// Stepping through the pictures of a panel (<see cref="Gallery"/>) adds a strip on each
/// side with a small preview of the previous and next picture and the arrow key that
/// goes there; a click on a strip steps too. Colours are read from <see cref="Theme"/> on
/// every paint.
/// </summary>
internal sealed class ImageView : Control
{
    /// <summary>What a side strip shows about the picture it leads to.</summary>
    public sealed class Neighbour
    {
        public string Name { get; init; } = string.Empty;
        /// <summary>The small preview; null while it is being made or when the picture cannot be decoded.</summary>
        public Image? Thumb { get; set; }
        public bool Pending { get; set; }
        public bool Failed { get; set; }
    }

    private Image? _image;
    private bool _gallery;
    private Neighbour? _previous;
    private Neighbour? _next;
    private int _hover;   // -1 the left strip, +1 the right one, 0 neither

    /// <summary>A strip was clicked: -1 previous, +1 next.</summary>
    public event Action<int>? StepRequested;

    public ImageView()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.Selectable, true);
        TabStop = true;
    }

    public Image? Image
    {
        get => _image;
        set { _image = value; Invalidate(); }
    }

    private string? _message;

    /// <summary>Said in the middle of the view when there is no picture to show - why it could not be decoded.</summary>
    public string? Message
    {
        get => _message;
        set { _message = value; Invalidate(); }
    }

    /// <summary>Stepping is on: both side strips are drawn, an empty one says it is the first or last picture.</summary>
    public bool Gallery
    {
        get => _gallery;
        set { _gallery = value; Invalidate(); }
    }

    /// <summary>The previous picture, or null at the first one.</summary>
    public Neighbour? Previous
    {
        get => _previous;
        set { _previous = value; Invalidate(); }
    }

    /// <summary>The next picture, or null at the last one.</summary>
    public Neighbour? Next
    {
        get => _next;
        set { _next = value; Invalidate(); }
    }

    /// <summary>The arrow on the key caps - big enough to be the first thing seen on a strip.</summary>
    private static readonly Font ArrowFont = new("Segoe UI", 15f, FontStyle.Bold);

    /// <summary>The longer side of a preview in the strips, before DPI scaling.</summary>
    public const int ThumbSize = 136;

    private int StripWidth => _gallery ? LogicalToDeviceUnits(ThumbSize + 28) : 0;

    private Rectangle LeftStrip => new(0, 0, StripWidth, ClientSize.Height);
    private Rectangle RightStrip => new(ClientSize.Width - StripWidth, 0, StripWidth, ClientSize.Height);

    private static readonly HashSet<string> PictureExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".jpe", ".jfif", ".png", ".gif", ".bmp", ".dib", ".tif", ".tiff", ".ico",
        // these go through WIC and need a codec in Windows (see PictureDecoder)
        ".heic", ".heif", ".hif", ".webp", ".avif", ".jxr", ".wdp"
    };

    /// <summary>The kinds the viewer shows as a picture - GDI+ draws the first row, WIC the rest.</summary>
    public static bool IsPictureName(string path) => PictureExtensions.Contains(Path.GetExtension(path));

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Surface);
        if (ClientSize.Width <= 0 || ClientSize.Height <= 0) return;

        var strip = StripWidth;
        var middle = new Rectangle(strip, 0, Math.Max(1, ClientSize.Width - 2 * strip), ClientSize.Height);
        if (_gallery)
        {
            DrawStrip(g, LeftStrip, _previous, forward: false);
            DrawStrip(g, RightStrip, _next, forward: true);
        }

        if (_image == null)
        {
            if (string.IsNullOrEmpty(_message)) return;
            var pad = LogicalToDeviceUnits(24);
            TextRenderer.DrawText(g, _message, Font, Rectangle.Inflate(middle, -pad, -pad),
                Theme.SurfaceDim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
            return;
        }

        var margin = LogicalToDeviceUnits(8);
        DrawFitted(g, _image, Rectangle.Inflate(middle, -margin, -margin), highQuality: true);
    }

    /// <summary>Draws the picture centred in the box, shrunk to fit and never enlarged.</summary>
    private static void DrawFitted(Graphics g, Image image, Rectangle box, bool highQuality)
    {
        if (box.Width <= 0 || box.Height <= 0) return;
        var scale = Math.Min(1.0, Math.Min((double)box.Width / image.Width, (double)box.Height / image.Height));
        var w = Math.Max(1, (int)Math.Round(image.Width * scale));
        var h = Math.Max(1, (int)Math.Round(image.Height * scale));
        var where = new Rectangle(box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h);
        g.InterpolationMode = scale < 1 && highQuality ? InterpolationMode.HighQualityBicubic
            : scale < 1 ? InterpolationMode.Bilinear : InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.DrawImage(image, where);
    }

    /// <summary>
    /// One side strip: the arrow key as a key cap, what it does, the preview and the file
    /// name - stacked and centred top to bottom. At the end of the list the strip stays,
    /// dimmed, and says so - the arrow there does nothing.
    /// </summary>
    private void DrawStrip(Graphics g, Rectangle strip, Neighbour? n, bool forward)
    {
        var pad = LogicalToDeviceUnits(8);
        var card = Rectangle.Inflate(strip, -pad, -pad);
        var hot = n != null && _hover == (forward ? 1 : -1);
        using (var fill = new SolidBrush(hot ? Theme.ButtonHover : Theme.SurfaceAlt))
            g.FillRectangle(fill, card);
        if (hot)
            using (var edge = new Pen(Theme.Accent))
                g.DrawRectangle(edge, card.X, card.Y, card.Width - 1, card.Height - 1);

        var thumb = LogicalToDeviceUnits(ThumbSize);
        var capH = ArrowFont.Height + LogicalToDeviceUnits(8);
        var capW = LogicalToDeviceUnits(56);
        var gap = LogicalToDeviceUnits(6);
        var line = Theme.SmallFont.Height;
        var total = capH + gap + line + gap + thumb + gap + line;
        var y = card.Y + Math.Max(0, (card.Height - total) / 2);
        var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;

        // the key cap - the arrow that does this
        var cap = new Rectangle(card.X + (card.Width - capW) / 2, y, capW, capH);
        var active = n != null;
        using (var capFill = new SolidBrush(Theme.ButtonFace))
            g.FillRectangle(capFill, cap);
        using (var capEdge = new Pen(active ? Theme.Accent : Theme.SurfaceLine, LogicalToDeviceUnits(2)))
            g.DrawRectangle(capEdge, cap.X + 1, cap.Y + 1, cap.Width - 2, cap.Height - 2);
        TextRenderer.DrawText(g, forward ? "\u2192" : "\u2190", ArrowFont, cap, active ? Theme.Accent : Theme.SurfaceDim, flags);
        y += capH + gap;

        var label = active ? (forward ? "Next  (Right)" : "Previous  (Left)") : (forward ? "Last picture" : "First picture");
        TextRenderer.DrawText(g, label, Theme.SmallFont, new Rectangle(card.X, y, card.Width, line), active ? Theme.SurfaceText : Theme.SurfaceDim, flags);
        y += line + gap;
        if (n == null) return;

        // the preview, or a frame that says why there is none
        var box = new Rectangle(card.X + (card.Width - thumb) / 2, y, thumb, thumb);
        if (n.Thumb != null)
            DrawFitted(g, n.Thumb, box, highQuality: false);
        else
        {
            using (var edge = new Pen(Theme.SurfaceLine))
                g.DrawRectangle(edge, box.X, box.Y, box.Width - 1, box.Height - 1);
            TextRenderer.DrawText(g, n.Pending ? "..." : "cannot be shown", Theme.SmallFont, box, Theme.SurfaceDim, flags);
        }
        y += thumb + gap;

        TextRenderer.DrawText(g, n.Name, Theme.SmallFont, new Rectangle(card.X + pad, y, card.Width - 2 * pad, line),
            Theme.SurfaceText, flags | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
    }

    private int HitStrip(Point p)
    {
        if (!_gallery) return 0;
        if (LeftStrip.Contains(p) && _previous != null) return -1;
        if (RightStrip.Contains(p) && _next != null) return 1;
        return 0;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var hit = HitStrip(e.Location);
        if (hit == _hover) return;
        _hover = hit;
        Cursor = hit != 0 ? Cursors.Hand : Cursors.Default;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover == 0) return;
        _hover = 0;
        Cursor = Cursors.Default;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (e.Button != MouseButtons.Left) return;
        var hit = HitStrip(e.Location);
        if (hit != 0) StepRequested?.Invoke(hit);
    }
}
