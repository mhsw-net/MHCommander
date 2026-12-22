using System.Runtime.InteropServices;

namespace MHCommander;

/// <summary>
/// The shell verbs the application borrows rather than reimplements: the Properties
/// sheet (Alt+Enter) and "open the folder in Explorer". ShellExecuteEx, not
/// Process.Start - the latter cannot ask for a verb that needs the item's id list.
/// </summary>
internal static class ShellVerbs
{
    /// <summary>The Properties window for a file or a folder. False with the reason if the shell said no.</summary>
    public static bool ShowProperties(IntPtr owner, string path, out string? error)
    {
        error = null;
        var info = new SHELLEXECUTEINFO
        {
            cbSize = Marshal.SizeOf<SHELLEXECUTEINFO>(),
            fMask = SEE_MASK_INVOKEIDLIST | SEE_MASK_NOASYNC,
            hwnd = owner,
            lpVerb = "properties",
            lpFile = path,
            nShow = SW_SHOW
        };

        if (ShellExecuteEx(ref info)) return true;
        error = Marshal.GetLastWin32Error().AsMessage();
        return false;
    }

    /// <summary>
    /// Starts a file elevated the way Explorer's "Run as administrator" does: the shell's
    /// runas verb, with this window as the owner and Windows free to show its own UI.
    ///
    /// Not Process.Start: with ErrorDialog off (the default) .NET passes no owner and
    /// SEE_MASK_FLAG_NO_UI. Windows then may not show the prompts it puts in front of a
    /// downloaded file - SmartScreen, Smart App Control - and refuses instead; a .bat that
    /// Explorer ran as administrator came back "blocked by an application control policy".
    /// The UAC prompt also gets this window as its parent rather than flashing in the taskbar.
    /// </summary>
    /// <returns>0 when started, otherwise the Win32 error - 1223 is a No in the UAC prompt.</returns>
    public static int RunAsAdmin(IntPtr owner, string path, string? directory, string? arguments = null)
    {
        var info = new SHELLEXECUTEINFO
        {
            cbSize = Marshal.SizeOf<SHELLEXECUTEINFO>(),
            fMask = SEE_MASK_NOASYNC | SEE_MASK_FLAG_DDEWAIT,
            hwnd = owner,
            lpVerb = "runas",
            lpFile = path,
            lpParameters = arguments,
            lpDirectory = directory,
            nShow = SW_SHOWNORMAL
        };
        return ShellExecuteEx(ref info) ? 0 : Marshal.GetLastWin32Error();
    }

    private const uint SEE_MASK_FLAG_DDEWAIT = 0x00000100;
    private const int SW_SHOWNORMAL = 1;

    private const uint SEE_MASK_INVOKEIDLIST = 0x0000000C;
    private const uint SEE_MASK_NOASYNC = 0x00000100;
    private const int SW_SHOW = 5;

    // wide API - CharSet.Unicode or the strings go across as ANSI
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHELLEXECUTEINFO
    {
        public int cbSize;
        public uint fMask;
        public IntPtr hwnd;
        public string? lpVerb;
        public string? lpFile;
        public string? lpParameters;
        public string? lpDirectory;
        public int nShow;
        public IntPtr hInstApp;
        public IntPtr lpIDList;
        public string? lpClass;
        public IntPtr hkeyClass;
        public uint dwHotKey;
        public IntPtr hIcon;
        public IntPtr hProcess;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShellExecuteEx(ref SHELLEXECUTEINFO info);
}
