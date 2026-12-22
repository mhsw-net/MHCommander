using System.Security.Principal;

namespace MHCommander;

/// <summary>
/// Whether this process runs as administrator, and the switch to a copy that does.
/// With UAC on, an administrator's programs get a filtered token: the Administrators
/// group is there but only for deny, so IsInRole is true only in an elevated process.
/// </summary>
internal static class Elevation
{
    public static bool IsAdmin { get; } = Check();

    /// <summary>On the command line of the elevated copy - it skips what the first start did already.</summary>
    public const string RestartedArg = "/elevated";

    /// <summary>True when this process is the elevated copy started by Switch to admin.</summary>
    public static bool Restarted =>
        Environment.GetCommandLineArgs().Skip(1).Any(a => string.Equals(a, RestartedArg, StringComparison.OrdinalIgnoreCase));

    private static bool Check()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;   // cannot tell - offer the switch, Windows will sort it out
        }
    }
}
