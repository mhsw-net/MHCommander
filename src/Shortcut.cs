using System.Runtime.InteropServices;
using System.Text;

namespace MHCommander;

/// <summary>
/// Reads where a .lnk file points. Enter on a shortcut to a folder goes to that folder
/// in the panel, as Total Commander does, instead of handing it to the shell - which
/// would open a File Explorer window.
/// </summary>
internal static class Shortcut
{
    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink { }

    // only the members up to GetPath are called; the order is the vtable, it must stay as it is
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int max, IntPtr findData, uint flags);
    }

    [ComImport, Guid("0000010B-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPersistFile
    {
        void GetClassID(out Guid id);
        [PreserveSig] int IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string file, uint mode);
    }

    private const uint SLGP_RAWPATH = 0x4;

    /// <summary>
    /// The target as written in the shortcut, environment variables expanded; empty for a
    /// shortcut to something that is not a path (Control Panel, a shell folder). Does no
    /// network round trip - the link is only read, not resolved.
    /// </summary>
    public static string TargetOf(string lnk)
    {
        var link = new ShellLink();
        try
        {
            ((IPersistFile)link).Load(LongPath.Prefix(lnk), 0);
            var path = new StringBuilder(32768);
            ((IShellLinkW)link).GetPath(path, path.Capacity, IntPtr.Zero, SLGP_RAWPATH);
            return Environment.ExpandEnvironmentVariables(path.ToString());
        }
        finally
        {
            Marshal.ReleaseComObject(link);
        }
    }

    /// <summary>
    /// Where the panel should go for this shortcut: a folder, or a ZIP to open like one.
    /// Null when the target is a file to run, or not there. Runs on a worker thread - the
    /// target may be on a share that takes its time to answer.
    /// </summary>
    public static string? PanelTarget(string lnk)
    {
        string target;
        try { target = TargetOf(lnk); }
        catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException or ArgumentException) { return null; }
        if (target.Length == 0) return null;
        if (LongPath.DirectoryExists(target)) return LongPath.Clean(target);
        if (ZipFolder.IsZipName(target) && LongPath.FileExists(target)) return target;
        return null;
    }
}
