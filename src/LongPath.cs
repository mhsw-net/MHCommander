namespace MHCommander;

/// <summary>
/// Paths past the 260 character limit. .NET Framework 4.8 passes a plain long path to
/// Windows as it is, and without the longPathAware manifest plus the LongPathsEnabled
/// policy Windows refuses it - "part of the path not found". The \\?\ spelling works
/// everywhere, so every call that may get a long path goes through <see cref="Prefix"/>.
/// What the user sees (panel paths, FsEntry.FullPath, messages) stays unprefixed.
/// </summary>
internal static class LongPath
{
    /// <summary>
    /// Folders run out at 248 (MAX_PATH less room for an 8.3 name), so that is where the
    /// prefix starts. A shorter path is left alone - it works, and the prefix switches off
    /// the normalisation some callers rely on.
    /// </summary>
    private const int Limit = 248;

    /// <summary>The \\?\ form when the path needs it; \\?\UNC\server\share for a share.</summary>
    public static string Prefix(string path)
    {
        if (path.Length < Limit || path.StartsWith(@"\\?\", StringComparison.Ordinal)) return path;
        return NetPath.IsUnc(path) ? @"\\?\UNC" + path.Substring(1) : @"\\?\" + path;
    }

    /// <summary>The path as the user reads it, prefix or not.</summary>
    public static string Strip(string path)
    {
        if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) return @"\\" + path.Substring(8);
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) return path.Substring(4);
        return path;
    }

    /// <summary>
    /// A full path without the backslash at its end, unless it is a root (<c>C:\</c>).
    /// GetFullPath keeps a typed <c>C:\Windows\</c> as it is, and then its parent is the
    /// folder itself and two spellings of one folder do not compare equal.
    /// </summary>
    public static string Clean(string path)
    {
        if (path.Length <= 3 || !path.EndsWith("\\", StringComparison.Ordinal)) return path;
        var trimmed = path.TrimEnd('\\');
        // \\server\share\ keeps its slash only as far as the share; C:\ stays C:\
        return trimmed.Length == 2 && trimmed[1] == ':' ? trimmed + "\\" : trimmed;
    }

    /// <summary>
    /// True for a junction or a symlink - a folder that leads somewhere else and must never
    /// be walked or emptied through. The ReparsePoint attribute alone says too much: OneDrive
    /// folders carry it as well and are ordinary folders. What tells them apart is the
    /// name-surrogate bit of the reparse tag. A tag that cannot be read counts as a link,
    /// which is the safe side.
    /// </summary>
    public static bool IsLink(string path, FileAttributes attributes)
    {
        if ((attributes & FileAttributes.ReparsePoint) == 0) return false;
        var handle = FindFirstFile(Prefix(path.Length > 3 ? path.TrimEnd('\\') : path), out var data);
        if (handle == new IntPtr(-1)) return true;
        FindClose(handle);
        return (data.dwReserved0 & 0x20000000) != 0;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private struct WIN32_FIND_DATA
    {
        public uint dwFileAttributes;
        // FILETIMEs as two uints each: a long would be aligned to 8 and push every field
        // after it four bytes off - the tag then read as part of the size
        public uint ftCreationLow, ftCreationHigh;
        public uint ftLastAccessLow, ftLastAccessHigh;
        public uint ftLastWriteLow, ftLastWriteHigh;
        public uint nFileSizeHigh;
        public uint nFileSizeLow;
        public uint dwReserved0;
        public uint dwReserved1;
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 260)]
        public string cFileName;
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 14)]
        public string cAlternateFileName;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindFirstFile(string name, out WIN32_FIND_DATA data);

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool FindClose(IntPtr handle);

    public static bool DirectoryExists(string path) => Directory.Exists(Prefix(path));

    public static bool FileExists(string path) => File.Exists(Prefix(path));
}
