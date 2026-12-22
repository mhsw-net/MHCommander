using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace MHCommander;

/// <summary>
/// The application's shortcut in the user's Start menu. Pinning to the taskbar from code
/// is closed to an unpackaged exe (the API wants a package identity and a token only
/// Microsoft hands out), but a Start menu entry is plain, supported shell work - and
/// from there, or from the running window's taskbar icon, pinning is one click.
///
/// The shortcut is written through IShellLink, the same object Explorer uses; WScript
/// would do it too, but would need dynamic and the Microsoft.CSharp reference.
/// </summary>
internal static class StartMenu
{
    public enum State { Missing, Here, Elsewhere }

    /// <summary>%APPDATA%\Microsoft\Windows\Start Menu\Programs\MHCommander.lnk - per user, no admin needed.</summary>
    public static string ShortcutPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "MHCommander.lnk");

    /// <summary>Whether the shortcut is there, and whether it starts this very exe.</summary>
    public static State Check()
    {
        var path = ShortcutPath;
        if (!File.Exists(path)) return State.Missing;
        try
        {
            var link = (IShellLinkW)new ShellLink();
            ((IPersistFile)link).Load(path, 0);   // STGM_READ
            var target = new StringBuilder(1024);
            link.GetPath(target, target.Capacity, IntPtr.Zero, SLGP_RAWPATH);
            return string.Equals(target.ToString(), Application.ExecutablePath, StringComparison.OrdinalIgnoreCase)
                ? State.Here
                : State.Elsewhere;
        }
        catch
        {
            return State.Elsewhere;   // a broken .lnk is as good as a stale one - it gets rewritten
        }
    }

    /// <summary>Writes (or rewrites) the shortcut to this exe. False with the reason if the shell refused.</summary>
    public static bool Create(out string? error)
    {
        error = null;
        try
        {
            var exe = Application.ExecutablePath;
            var link = (IShellLinkW)new ShellLink();
            link.SetPath(exe);
            // the left panel opens on the working directory - home is the useful one
            link.SetWorkingDirectory(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            link.SetDescription("Two panel file manager");
            link.SetIconLocation(exe, 0);

            var path = ShortcutPath;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            ((IPersistFile)link).Save(path, true);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private const uint SLGP_RAWPATH = 0x4;

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink { }

    // wide interface - every string parameter is LPWStr, or it goes across as ANSI
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int cch, IntPtr findData, uint flags);
        void GetIDList(out IntPtr pidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int cch);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int cch);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int cch);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(out short hotkey);
        void SetHotkey(short hotkey);
        void GetShowCmd(out int showCmd);
        void SetShowCmd(int showCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int cch, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
        void Resolve(IntPtr hwnd, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }
}
