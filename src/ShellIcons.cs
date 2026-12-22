using System.Runtime.InteropServices;

namespace MHCommander;

/// <summary>
/// Small file-type icons pulled from the shell. Icons are cached per extension, so a
/// directory full of files costs one shell call per distinct type, not per file.
/// Exes, shortcuts and .ico files have an icon of their own; that one is read in the
/// background, so the list shows up at once.
/// </summary>
internal static class ShellIcons
{
    public static ImageList Images { get; } = new()
    {
        ImageSize = new Size(16, 16),
        ColorDepth = ColorDepth.Depth32Bit
    };

    private static readonly Dictionary<string, int> Cache = new(StringComparer.OrdinalIgnoreCase);

    private const uint SHGFI_ICON = 0x000000100;
    private const uint SHGFI_SMALLICON = 0x000000001;
    private const uint SHGFI_USEFILEATTRIBUTES = 0x000000010;
    private const uint FILE_ATTRIBUTE_NORMAL = 0x00000080;
    private const uint FILE_ATTRIBUTE_DIRECTORY = 0x00000010;

    // wide API - the struct must marshal its strings as Unicode
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes,
        ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    /// <summary>
    /// Index into <see cref="Images"/>, or -1 when the shell has nothing to offer. A file
    /// with an icon of its own that has not been read yet gets the icon of its type for
    /// now - <see cref="FetchOwn"/> brings the real one later.
    /// </summary>
    public static int IndexFor(FsEntry e)
    {
        if (HasOwnIcon(e) && Cache.TryGetValue(e.FullPath, out var own)) return own;

        // executables and shortcuts carry their own icon, everything else goes by extension
        var key = e.IsParent ? "@up"
                : e.IsDir ? "@dir"
                : e.ExtPart.Length == 0 ? "@file"
                : "." + e.ExtPart;

        if (Cache.TryGetValue(key, out var cached)) return cached;

        var path = key switch
        {
            "@up" or "@dir" => Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "@file" => "file",
            _ => key.StartsWith(".") ? "file" + key : key
        };

        var index = Load(path, e.IsDir || e.IsParent);
        Cache[key] = index;
        return index;
    }

    /// <summary>An exe, shortcut or icon on a local disk - its icon is read out of the file itself.</summary>
    private static bool HasOwnIcon(FsEntry e) =>
        !e.IsDir && !e.InArchive && IsUnique(e.ExtPart) && IsLocal(e.FullPath);

    /// <summary>The entries whose own icon is still to be read.</summary>
    public static bool NeedsOwnIcon(FsEntry e) => HasOwnIcon(e) && !Cache.ContainsKey(e.FullPath);

    /// <summary>
    /// Reads the icons files carry inside them, off the UI thread. Each one means opening
    /// the file, and the virus scanner gets to look at every exe first - a Downloads folder
    /// with a hundred installers held the list blank for seconds. Each icon goes into
    /// <see cref="Images"/> on the UI thread and <paramref name="done"/> hears its path and
    /// index. Stops as soon as <paramref name="cancelled"/> says the list moved on.
    /// </summary>
    public static void FetchOwn(Control owner, IReadOnlyList<string> paths,
                                Func<bool> cancelled, Action<string, int> done)
    {
        // the shell wants COM, and an STA of its own keeps it off the pool threads
        var thread = new Thread(() =>
        {
            foreach (var path in paths)
            {
                if (cancelled() || owner.IsDisposed) return;
                var icon = Extract(path, isDir: false);
                try
                {
                    owner.BeginInvoke(new Action(() =>
                    {
                        // the other panel may have read the same file in the meantime
                        if (!Cache.TryGetValue(path, out var index))
                        {
                            index = icon != null ? Add(icon) : -1;
                            Cache[path] = index;
                        }
                        else icon?.Dispose();
                        if (index >= 0 && !cancelled()) done(path, index);
                    }));
                }
                catch (InvalidOperationException)
                {
                    icon?.Dispose();   // the window is gone
                    return;
                }
            }
        })
        { IsBackground = true, Name = "Icons" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    private static bool IsUnique(string ext) =>
        ext.Equals("exe", StringComparison.OrdinalIgnoreCase) ||
        ext.Equals("lnk", StringComparison.OrdinalIgnoreCase) ||
        ext.Equals("ico", StringComparison.OrdinalIgnoreCase);

    private static readonly Dictionary<string, bool> LocalRoots = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Only a local disk gets an icon read out of the file itself. Over SMB that one shell
    /// call per exe or shortcut is a round trip - and a .lnk makes the shell go and resolve
    /// what it points at, which is where seconds go. Remote files get the icon of their
    /// type, which is cached and costs nothing.
    /// </summary>
    private static bool IsLocal(string path)
    {
        if (path.Length < 3 || path[1] != ':') return false;   // UNC and anything odd: no

        var root = path.Substring(0, 3);
        lock (LocalRoots)
        {
            if (LocalRoots.TryGetValue(root, out var known)) return known;
            var type = GetDriveType(root);
            var local = type == DRIVE_FIXED || type == DRIVE_RAMDISK;
            LocalRoots[root] = local;
            return local;
        }
    }

    private const uint DRIVE_FIXED = 3;
    private const uint DRIVE_RAMDISK = 6;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern uint GetDriveType(string root);

    private static int Load(string path, bool isDir)
    {
        var icon = Extract(path, isDir);
        return icon != null ? Add(icon) : -1;
    }

    private static int Add(Icon icon)
    {
        try
        {
            Images.Images.Add(icon);
            return Images.Images.Count - 1;
        }
        catch
        {
            return -1;
        }
        finally
        {
            icon.Dispose();   // the image list keeps its own copy
        }
    }

    /// <summary>Asks the shell for the small icon. Safe off the UI thread - it touches no control.</summary>
    private static Icon? Extract(string path, bool isDir)
    {
        var info = new SHFILEINFO();
        var flags = SHGFI_ICON | SHGFI_SMALLICON | SHGFI_USEFILEATTRIBUTES;
        var attr = isDir ? FILE_ATTRIBUTE_DIRECTORY : FILE_ATTRIBUTE_NORMAL;

        if (SHGetFileInfo(path, attr, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(), flags) == IntPtr.Zero
            || info.hIcon == IntPtr.Zero)
            return null;

        try
        {
            using var icon = Icon.FromHandle(info.hIcon);
            return (Icon)icon.Clone();
        }
        catch
        {
            return null;
        }
        finally
        {
            DestroyIcon(info.hIcon);
        }
    }
}
