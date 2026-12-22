using System.ComponentModel;
using System.Runtime.InteropServices;

namespace MHCommander;

/// <summary>
/// Everything the panels need to treat \\server\share like a drive: recognising the
/// shapes of a UNC path, listing the shares a server offers, and free space that works
/// on a share as well as on a local disk.
///
/// The framework helpers are no use above the share level - Path.GetFullPath and
/// Path.GetPathRoot both throw on a bare \\server, and DriveInfo only knows drive
/// letters - so those two cases are handled here before anything else touches the path.
/// </summary>
internal static class NetPath
{
    public static bool IsUnc(string path) =>
        path.Length > 2 && (path[0] == '\\' || path[0] == '/') && (path[1] == '\\' || path[1] == '/');

    /// <summary>
    /// True for \\server and \\server\ - a machine name with no share behind it. The
    /// server name comes back without the leading slashes.
    /// </summary>
    public static bool TryGetServerRoot(string path, out string server)
    {
        server = string.Empty;
        if (!IsUnc(path)) return false;

        var rest = path.Substring(2).Replace('/', '\\').TrimEnd('\\');
        if (rest.Length == 0 || rest.IndexOf('\\') >= 0) return false;

        server = rest;
        return true;
    }

    /// <summary>The canonical form this application navigates to: <c>\\server</c>.</summary>
    public static string ServerRoot(string server) => @"\\" + server;

    /// <summary>
    /// Root of a path - a drive letter, <c>\\server\share\</c>, or <c>\\server</c> for a
    /// server on its own. Empty when the path has no root that can be worked out.
    /// </summary>
    public static string RootOf(string path)
    {
        if (path.Length == 0) return string.Empty;
        if (Portable.IsDevicePath(path)) return Portable.RootOf(path);
        if (TryGetServerRoot(path, out var server)) return ServerRoot(server);
        try
        {
            return Path.GetPathRoot(path) ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    /// <summary>
    /// Free and total bytes of whatever holds <paramref name="path"/>. Works on a UNC
    /// share, where DriveInfo cannot help. False when the target does not answer.
    /// </summary>
    public static bool TryGetSpace(string path, out long free, out long total)
    {
        free = total = 0;
        if (path.Length == 0) return false;

        var dir = path.EndsWith("\\") ? path : path + "\\";
        if (!GetDiskFreeSpaceEx(dir, out var available, out var size, out _)) return false;
        if (size == 0) return false;

        free = (long)available;
        total = (long)size;
        return true;
    }

    /// <summary>
    /// The disk shares <paramref name="server"/> is willing to show. Hidden admin shares
    /// (C$, ADMIN$) are not in the list - the server does not advertise them.
    /// </summary>
    public static (List<string> shares, string? error) EnumerateShares(string server)
    {
        var shares = new List<string>();
        var target = new NetResource
        {
            Scope = RESOURCE_GLOBALNET,
            Type = RESOURCETYPE_DISK,
            DisplayType = RESOURCEDISPLAYTYPE_SERVER,
            Usage = RESOURCEUSAGE_CONTAINER,
            RemoteName = ServerRoot(server)
        };

        var error = WNetOpenEnum(RESOURCE_GLOBALNET, RESOURCETYPE_DISK, 0, ref target, out var handle);
        if (error != NO_ERROR) return (shares, Describe(server, error));

        const int bufferSize = 32 * 1024;
        var buffer = Marshal.AllocHGlobal(bufferSize);
        var stride = Marshal.SizeOf<NetResource>();
        string? failure = null;
        try
        {
            while (true)
            {
                var count = -1;
                var size = bufferSize;
                error = WNetEnumResource(handle, ref count, buffer, ref size);
                if (error == ERROR_NO_MORE_ITEMS) break;
                if (error != NO_ERROR) { failure = Describe(server, error); break; }

                var item = buffer;
                for (var i = 0; i < count; i++)
                {
                    var entry = Marshal.PtrToStructure<NetResource>(item);
                    if (!string.IsNullOrEmpty(entry.RemoteName)) shares.Add(entry.RemoteName!);
                    item = IntPtr.Add(item, stride);
                }
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
            WNetCloseEnum(handle);
        }

        return (shares, failure);
    }

    private static string Describe(string server, int error) =>
        $@"\\{server}: {new Win32Exception(error).Message.TrimEnd('.')}";

    // ---- native ---------------------------------------------------------------------

    private const int NO_ERROR = 0;
    private const int ERROR_NO_MORE_ITEMS = 259;
    private const int RESOURCE_GLOBALNET = 0x00000002;
    private const int RESOURCETYPE_DISK = 0x00000001;
    private const int RESOURCEUSAGE_CONTAINER = 0x00000002;
    private const int RESOURCEDISPLAYTYPE_SERVER = 0x00000002;

    // wide API - without CharSet.Unicode the names marshal as ANSI and the call fails
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NetResource
    {
        public int Scope;
        public int Type;
        public int DisplayType;
        public int Usage;
        public string? LocalName;
        public string? RemoteName;
        public string? Comment;
        public string? Provider;
    }

    [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
    private static extern int WNetOpenEnum(int scope, int type, int usage, ref NetResource resource, out IntPtr handle);

    [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
    private static extern int WNetEnumResource(IntPtr handle, ref int count, IntPtr buffer, ref int bufferSize);

    [DllImport("mpr.dll")]
    private static extern int WNetCloseEnum(IntPtr handle);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetDiskFreeSpaceEx(string directory,
        out ulong freeBytesAvailable, out ulong totalBytes, out ulong totalFreeBytes);
}
