namespace MHCommander;

/// <summary>
/// The window icon, loaded once from the embedded app.ico. The same file is also the
/// exe icon through &lt;ApplicationIcon&gt; in the .csproj - keep the two in step.
/// </summary>
internal static class AppIcon
{
    private static readonly Lazy<Icon?> Loaded = new(() =>
    {
        using var stream = typeof(AppIcon).Assembly.GetManifestResourceStream("MHCommander.app.ico");
        return stream == null ? null : new Icon(stream);
    });

    public static Icon? Value => Loaded.Value;

    /// <summary>Gives a window the application icon, or leaves the default one if it is missing.</summary>
    public static void Apply(Form form)
    {
        if (Value != null) form.Icon = Value;
    }
}
