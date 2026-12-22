namespace MHCommander;

internal enum ThemeMode { Dark, Light }

/// <summary>
/// The whole MHSW.NET palette, in both modes. Every colour in the app comes from here -
/// nothing hard-codes an RGB triplet of its own. Colours are properties, not constants,
/// so a mode switch changes what the drawing code reads on the next repaint.
/// </summary>
internal static class Theme
{
    /// <summary>Raised after <see cref="Mode"/> changes so the windows can recolour themselves.</summary>
    public static event Action? Changed;

    private static ThemeMode _mode = ThemeMode.Dark;

    public static ThemeMode Mode
    {
        get => _mode;
        set
        {
            if (_mode == value) return;
            _mode = value;
            Changed?.Invoke();
        }
    }

    private static bool IsDark => _mode == ThemeMode.Dark;

    private static Color Rgb(int r, int g, int b) => Color.FromArgb(r, g, b);

    // ---- window chrome ----------------------------------------------------------------
    public static Color Plane => IsDark ? Rgb(18, 20, 23) : Rgb(240, 242, 245);
    public static Color Ink => IsDark ? Rgb(214, 220, 230) : Rgb(30, 34, 40);
    public static Color Muted => IsDark ? Rgb(132, 140, 152) : Rgb(120, 126, 136);
    public static Color ButtonFace => IsDark ? Rgb(38, 42, 49) : Color.White;
    public static Color ButtonEdge => IsDark ? Rgb(62, 68, 78) : Rgb(206, 212, 220);
    public static Color ButtonHover => IsDark ? Rgb(46, 54, 66) : Rgb(234, 242, 251);
    public static Color FooterText => IsDark ? Rgb(120, 127, 138) : Rgb(130, 136, 146);

    // ---- file panels ------------------------------------------------------------------
    public static Color Surface => IsDark ? Rgb(24, 26, 30) : Color.White;
    public static Color SurfaceAlt => IsDark ? Rgb(32, 35, 41) : Rgb(234, 238, 243);
    public static Color SurfaceLine => IsDark ? Rgb(52, 56, 64) : Rgb(213, 219, 226);
    public static Color SurfaceText => IsDark ? Rgb(210, 216, 226) : Rgb(38, 42, 50);
    public static Color SurfaceDim => IsDark ? Rgb(140, 147, 158) : Rgb(126, 133, 144);

    // ---- roles in the file list -------------------------------------------------------
    public static Color DirText => IsDark ? Rgb(240, 244, 250) : Rgb(18, 22, 28);
    public static Color MarkText => IsDark ? Rgb(226, 96, 82) : Rgb(192, 57, 43);
    public static Color CursorFill => IsDark ? Rgb(38, 66, 98) : Rgb(203, 224, 245);
    public static Color CursorIdle => IsDark ? Rgb(46, 50, 58) : Rgb(226, 230, 236);
    public static Color PathBarText => IsDark ? Color.White : Color.White;

    // fixed in both modes - an alarm has to read as an alarm
    public static Color Alarm => Rgb(192, 57, 43);
    public static Color Accent => Rgb(52, 152, 219);

    // the PowerShell tile at the end of the command line - PowerShell's own blue, both modes
    public static Color ShellTile => Rgb(1, 36, 86);
    public static Color ShellTileHot => Rgb(10, 58, 122);
    public static Color ShellTileDown => Rgb(0, 26, 64);
    public static Color ShellInk => Color.White;

    public static readonly Font UiFont = new("Segoe UI", 9f);
    public static readonly Font UiBold = new("Segoe UI", 9f, FontStyle.Bold);
    public static readonly Font SmallFont = new("Segoe UI", 8f);
    public static readonly Font MonoFont = new("Consolas", 9.5f);
}

/// <summary>Settings that both panels share.</summary>
internal static class AppOptions
{
    /// <summary>Raised when an option changes; the panels reread themselves.</summary>
    public static event Action? Changed;

    private static bool _showHidden;

    /// <summary>
    /// F5 copies several files at once. Remembered for the session, so the choice does
    /// not have to be made again for every copy onto the same share.
    /// </summary>
    public static bool ParallelCopy { get; set; }

    /// <summary>Off by default, the way Explorer starts out.</summary>
    public static bool ShowHidden
    {
        get => _showHidden;
        set
        {
            if (_showHidden == value) return;
            _showHidden = value;
            Changed?.Invoke();
        }
    }
}
