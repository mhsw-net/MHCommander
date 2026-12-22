using System.Globalization;

namespace MHCommander;

/// <summary>One row of a file panel: a directory, a file, or the [..] parent link.</summary>
internal sealed class FsEntry
{
    public required string DisplayName { get; init; }   // full name as shown in the tooltip / used on disk
    public required string FullPath { get; init; }
    public required string NamePart { get; init; }      // name without extension (Total Commander splits them)
    public required string ExtPart { get; init; }       // extension without the dot
    public bool IsDir { get; init; }
    public bool IsParent { get; init; }
    public long Size { get; init; }
    public DateTime Modified { get; init; }
    public FileAttributes Attributes { get; init; }

    /// <summary>
    /// The shell parsing name of an item on a phone or camera (see <see cref="Portable"/>) -
    /// what the shell's copy engine is given. Null for anything on a disk.
    /// </summary>
    public string? ShellPath { get; init; }

    /// <summary>A row of a ZIP archive opened in the panel (see <see cref="ZipFolder"/>) - no file on the disk.</summary>
    public bool InArchive { get; init; }

    /// <summary>A .zip file on the disk - Enter opens it in the panel.</summary>
    public bool IsZip => !IsDir && !InArchive && ShellPath == null && ZipFolder.IsZipName(DisplayName);

    /// <summary>A shortcut on the disk - Enter on one that points to a folder goes there in the panel.</summary>
    public bool IsShortcut => !IsDir && !InArchive && ShellPath == null && ExtPart.Equals("lnk", StringComparison.OrdinalIgnoreCase);

    /// <summary>Marked with Space/Insert - independent of where the cursor is, like in Total Commander.</summary>
    public bool Marked { get; set; }

    /// <summary>
    /// A folder's total once Space or Alt+Shift+Enter has walked it; null until then. While
    /// the walk is still running it holds the running total, so the number grows on screen.
    /// </summary>
    public long? ComputedSize { get; set; }

    /// <summary>True while a worker is still walking the folder - the size column then spins.</summary>
    public bool Sizing { get; set; }

    /// <summary>Bytes the worker has counted so far; written with Interlocked, read by the UI timer.</summary>
    public long SizingProgress;

    /// <summary>
    /// The walk met a folder it was not let into - another user's profile, say - so the
    /// total is short. The Ext cell shows a red "!" and the status line says why.
    /// </summary>
    public bool SizeIncomplete { get; set; }

    /// <summary>
    /// The walk was let into nothing at all. A plain 0 would read as an empty folder, so
    /// the size column says "no access" instead.
    /// </summary>
    public bool NoAccess => IsDir && !Sizing && SizeIncomplete && ComputedSize == 0;

    /// <summary>False for a folder nobody has walked, is still being walked, or that could not be read.</summary>
    public bool SizeKnown => !IsDir || (ComputedSize != null && !Sizing && !NoAccess);

    /// <summary>What the size column and the sums use: the file size, or a folder's computed one.</summary>
    public long Shown => IsDir ? ComputedSize ?? 0 : Size;

    /// <summary>
    /// What the size column shows. Files are exact bytes. A walked folder is exact bytes
    /// up to a megabyte and "12,5 MB" / "1,2 GB" above it - a folder total runs to ten or
    /// more digits and would not fit the column, and nobody reads it to the byte anyway.
    /// </summary>
    public string SizeText => IsParent ? string.Empty
                            : NoAccess ? "no access"
                            : IsDir ? (ComputedSize is { } c ? FolderSize(c) : "<DIR>")
                            : Size.ToString("N0", CultureInfo.CurrentCulture);

    private static string FolderSize(long bytes) =>
        bytes < 1024 * 1024 ? bytes.ToString("N0", CultureInfo.CurrentCulture) : Format.Bytes(bytes);

    /// <summary>An entry for a path that did not come from a listing - the clipboard or a drop.</summary>
    public static FsEntry? FromPath(string path)
    {
        try
        {
            // the info objects get the \\?\ form a long path needs; FullName loses it again
            if (LongPath.DirectoryExists(path))
            {
                var d = new DirectoryInfo(LongPath.Prefix(path));
                return new FsEntry
                {
                    DisplayName = d.Name, FullPath = LongPath.Strip(d.FullName), NamePart = d.Name, ExtPart = string.Empty,
                    IsDir = true, Modified = d.LastWriteTime, Attributes = d.Attributes
                };
            }
            if (LongPath.FileExists(path))
            {
                var f = new FileInfo(LongPath.Prefix(path));
                var (name, ext) = Split(f.Name);
                return new FsEntry
                {
                    DisplayName = f.Name, FullPath = LongPath.Strip(f.FullName), NamePart = name, ExtPart = ext,
                    Size = f.Length, Modified = f.LastWriteTime, Attributes = f.Attributes
                };
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // treated as "not there"
        }
        return null;
    }

    public string DateText => Modified == default ? string.Empty : Modified.ToString("yyyy-MM-dd HH:mm");

    public string AttrText
    {
        get
        {
            if (IsParent) return string.Empty;
            var a = Attributes;
            return string.Concat(
                (a & FileAttributes.ReadOnly) != 0 ? "r" : "-",
                (a & FileAttributes.Archive) != 0 ? "a" : "-",
                (a & FileAttributes.Hidden) != 0 ? "h" : "-",
                (a & FileAttributes.System) != 0 ? "s" : "-");
        }
    }

    /// <summary>Splits a file name the way Total Commander does - dotfiles keep their leading dot.</summary>
    public static (string name, string ext) Split(string fileName)
    {
        var dot = fileName.LastIndexOf('.');
        if (dot <= 0 || dot == fileName.Length - 1) return (fileName, string.Empty);
        return (fileName.Substring(0, dot), fileName.Substring(dot + 1));
    }
}

internal enum SortKey { Name, Ext, Size, Date }
