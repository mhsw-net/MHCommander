using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace MHCommander;

/// <summary>
/// A ZIP archive opened in a panel like a folder, the way Total Commander does it. The
/// panel path simply goes on past the archive: <c>C:\data\photos.zip\2024\June</c>. Read
/// only - browse, view, open and copy out (F5); nothing is written into an archive.
///
/// The archive's table of contents is read once and kept while the file stays the same
/// (size and time), so walking about inside a big archive does not reread it per folder.
/// </summary>
internal static class ZipFolder
{
    /// <summary>An entry of the archive with its path inside it, backslashes, no leading one.</summary>
    internal sealed class Item
    {
        public required string Path { get; init; }
        public required string Name { get; init; }
        public bool IsDir { get; init; }
        public long Size { get; init; }
        public DateTime Modified { get; set; }
        /// <summary>The entry's own name in the archive; null for a folder only implied by its files.</summary>
        public string? EntryName { get; init; }
    }

    private sealed class Index
    {
        public required DateTime Stamp { get; init; }
        public required long Length { get; init; }
        public required Dictionary<string, Item> Items { get; init; }            // by path
        public required Dictionary<string, List<Item>> Children { get; init; }   // by parent path, "" = root
    }

    private static readonly Dictionary<string, Index> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static bool IsZipName(string name) => name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Splits a panel path into the archive file and the folder inside it. Only a part
    /// ending in .zip that is a file on the disk counts - a folder called "x.zip" is a
    /// folder. Paths with no ".zip" in them cost no disk query at all.
    /// </summary>
    public static bool TrySplit(string path, out string archive, out string inner)
    {
        archive = inner = string.Empty;
        if (path.IndexOf(".zip", StringComparison.OrdinalIgnoreCase) < 0) return false;
        if (Portable.IsDevicePath(path)) return false;

        var at = 0;
        while (true)
        {
            var dot = path.IndexOf(".zip", at, StringComparison.OrdinalIgnoreCase);
            if (dot < 0) return false;
            var end = dot + 4;
            at = end;
            if (end < path.Length && path[end] != '\\') continue;   // "x.zipper"
            var candidate = path.Substring(0, end);
            if (!IsArchiveFile(candidate)) continue;
            archive = candidate;
            inner = end < path.Length ? path.Substring(end).Trim('\\') : string.Empty;
            return true;
        }
    }

    public static bool IsInside(string path) => TrySplit(path, out _, out _);

    /// <summary>Known archives are not asked about again - the panel checks its path on every key.</summary>
    private static bool IsArchiveFile(string path)
    {
        lock (Cache) if (Cache.ContainsKey(path)) return true;
        return LongPath.FileExists(path);
    }

    private static Encoding NameEncoding()
    {
        // Explorer and old packers write names in the OEM code page (852 on Czech Windows)
        // and set no UTF-8 flag. Names that carry the flag are read as UTF-8 regardless.
        try { return Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage); }
        catch (Exception) { return Encoding.GetEncoding(437); }
    }

    private static ZipArchive OpenRead(string archive) =>
        new(new FileStream(LongPath.Prefix(archive), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete),
            ZipArchiveMode.Read, leaveOpen: false, entryNameEncoding: NameEncoding());

    /// <summary>
    /// A name to use on the disk: no rooted path, no "..", no drive - a crafted archive
    /// must not write outside the target ("zip slip"). Null when nothing safe is left.
    /// </summary>
    private static string? SafePath(string entryName)
    {
        var parts = entryName.Replace('/', '\\').Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries);
        var kept = new List<string>();
        foreach (var part in parts)
        {
            if (part == "." ) continue;
            if (part == ".." || part.IndexOf(':') >= 0 || part.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0) return null;
            kept.Add(part);
        }
        return kept.Count == 0 ? null : string.Join("\\", kept);
    }

    /// <summary>Runs on a worker thread. Throws when the file is not a readable ZIP.</summary>
    private static Index Load(string archive)
    {
        var info = new FileInfo(LongPath.Prefix(archive));
        if (!info.Exists) throw new FileNotFoundException($"{archive} is not there any more");
        lock (Cache)
        {
            if (Cache.TryGetValue(archive, out var known) && known.Stamp == info.LastWriteTimeUtc && known.Length == info.Length)
                return known;
        }

        var items = new Dictionary<string, Item>(StringComparer.OrdinalIgnoreCase);
        using (var zip = OpenRead(archive))
        {
            foreach (var entry in zip.Entries)
            {
                var path = SafePath(entry.FullName);
                if (path == null) continue;
                var isDir = entry.FullName.EndsWith("/", StringComparison.Ordinal) || entry.FullName.EndsWith("\\", StringComparison.Ordinal);
                DateTime modified;
                try { modified = entry.LastWriteTime.LocalDateTime; }
                catch (ArgumentOutOfRangeException) { modified = default; }
                items[path] = new Item
                {
                    Path = path,
                    Name = System.IO.Path.GetFileName(path),
                    IsDir = isDir,
                    Size = isDir ? 0 : entry.Length,
                    Modified = modified,
                    EntryName = entry.FullName
                };
            }
        }

        // folders that only exist as part of a file's path - many packers write no entry for them
        foreach (var path in items.Keys.ToList())
        {
            var parent = System.IO.Path.GetDirectoryName(path);
            while (!string.IsNullOrEmpty(parent) && !items.ContainsKey(parent!))
            {
                items[parent!] = new Item { Path = parent!, Name = System.IO.Path.GetFileName(parent!), IsDir = true };
                parent = System.IO.Path.GetDirectoryName(parent!);
            }
        }

        // a folder without an entry of its own has no date - it gets the newest one below it
        foreach (var item in items.Values.Where(i => !i.IsDir && i.Modified != default))
        {
            var parent = System.IO.Path.GetDirectoryName(item.Path);
            while (!string.IsNullOrEmpty(parent) && items.TryGetValue(parent!, out var folder) && folder.EntryName == null)
            {
                if (item.Modified > folder.Modified) folder.Modified = item.Modified;
                parent = System.IO.Path.GetDirectoryName(parent!);
            }
        }

        var children = new Dictionary<string, List<Item>>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items.Values)
        {
            var parent = System.IO.Path.GetDirectoryName(item.Path) ?? string.Empty;
            if (!children.TryGetValue(parent, out var list)) children[parent] = list = new List<Item>();
            list.Add(item);
        }

        var index = new Index { Stamp = info.LastWriteTimeUtc, Length = info.Length, Items = items, Children = children };
        lock (Cache) Cache[archive] = index;
        return index;
    }

    /// <summary>
    /// The rows of one folder inside the archive, with ".." first. Null when the folder
    /// is not in the archive. Runs on a worker thread.
    /// </summary>
    public static List<FsEntry>? List(string panelPath, string archive, string inner, out string? error)
    {
        error = null;
        Index index;
        try { index = Load(archive); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
        {
            error = $"Cannot open {System.IO.Path.GetFileName(archive)}: {ex.Message}";
            return null;
        }

        if (inner.Length > 0 && !(index.Items.TryGetValue(inner, out var folder) && folder.IsDir)) return null;

        var entries = new List<FsEntry>
        {
            new()
            {
                DisplayName = "..",
                FullPath = System.IO.Path.GetDirectoryName(panelPath) ?? panelPath,
                NamePart = "..",
                ExtPart = string.Empty,
                IsDir = true,
                IsParent = true,
                InArchive = true
            }
        };
        if (!index.Children.TryGetValue(inner, out var list)) return entries;

        foreach (var item in list)
        {
            var (name, ext) = item.IsDir ? (item.Name, string.Empty) : FsEntry.Split(item.Name);
            entries.Add(new FsEntry
            {
                DisplayName = item.Name,
                FullPath = System.IO.Path.Combine(panelPath, item.Name),
                NamePart = name,
                ExtPart = ext,
                IsDir = item.IsDir,
                Size = item.Size,
                Modified = item.Modified,
                InArchive = true
            });
        }
        return entries;
    }

    /// <summary>Everything under a folder of the archive, added up - from the table of contents, no unpacking.</summary>
    public static long SizeOf(string panelPath)
    {
        if (!TrySplit(panelPath, out var archive, out var inner)) return 0;
        Index index;
        try { index = Load(archive); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException) { return 0; }
        var prefix = inner + "\\";
        return index.Items.Values.Where(i => !i.IsDir && i.Path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).Sum(i => i.Size);
    }

    /// <summary>One file to unpack: where it is in the archive and where it goes on the disk.</summary>
    internal sealed record Planned(string EntryName, string Target, long Size, DateTime Modified);

    /// <summary>
    /// What copying <paramref name="sources"/> (panel paths inside one archive) into
    /// <paramref name="targetFolder"/> means file by file, folders included. Each source
    /// lands under its own name; a folder brings everything below it.
    /// </summary>
    public static (List<Planned> Files, List<string> Folders) Plan(IEnumerable<string> sources, string targetFolder)
    {
        var files = new List<Planned>();
        var folders = new List<string>();
        foreach (var source in sources)
        {
            if (!TrySplit(source, out var archive, out var inner) || inner.Length == 0) continue;
            var index = Load(archive);
            if (!index.Items.TryGetValue(inner, out var item)) continue;
            var cut = (System.IO.Path.GetDirectoryName(inner) ?? string.Empty).Length;

            string Where(Item i) => System.IO.Path.Combine(targetFolder, cut == 0 ? i.Path : i.Path.Substring(cut + 1));

            if (!item.IsDir)
            {
                if (item.EntryName != null) files.Add(new Planned(item.EntryName, Where(item), item.Size, item.Modified));
                continue;
            }
            folders.Add(Where(item));
            var prefix = inner + "\\";
            foreach (var below in index.Items.Values.Where(i => i.Path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
            {
                if (below.IsDir) folders.Add(Where(below));
                else if (below.EntryName != null) files.Add(new Planned(below.EntryName, Where(below), below.Size, below.Modified));
            }
        }
        return (files, folders);
    }

    /// <summary>
    /// Unpacks the planned files. <paramref name="progress"/> hears the bytes done so far;
    /// <paramref name="cancelled"/> is asked between buffers. A file stopped half way is
    /// deleted, so no truncated copy is left looking whole. Runs on a worker thread.
    /// </summary>
    public static void Extract(string archive, List<Planned> files, List<string> folders,
                               Action<long> progress, Func<bool> cancelled)
    {
        foreach (var folder in folders) Directory.CreateDirectory(LongPath.Prefix(folder));
        if (files.Count == 0) return;

        long done = 0;
        var buffer = new byte[1 << 16];
        using var zip = OpenRead(archive);
        var byName = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
        foreach (var entry in zip.Entries) byName[entry.FullName] = entry;

        foreach (var file in files)
        {
            if (cancelled()) return;
            if (!byName.TryGetValue(file.EntryName, out var entry)) continue;
            var parent = System.IO.Path.GetDirectoryName(file.Target);
            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(LongPath.Prefix(parent!));

            var target = LongPath.Prefix(file.Target);
            var finished = false;
            var created = false;   // only a file this code wrote may be taken away again
            try
            {
                // the entry first: one that cannot be opened (a compression ZipArchive does
                // not know, a damaged header) must leave the file already there untouched
                using (var input = entry.Open())
                {
                if (File.Exists(target)) File.SetAttributes(target, FileAttributes.Normal);   // a read-only copy from before
                using (var output = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    created = true;
                    int read;
                    while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        if (cancelled()) return;
                        output.Write(buffer, 0, read);
                        done += read;
                        progress(done);
                    }
                }
                }
                if (file.Modified != default) File.SetLastWriteTime(target, file.Modified);
                finished = true;
            }
            finally
            {
                if (created && !finished) { try { File.Delete(target); } catch (Exception) { /* left to the user */ } }
            }
        }
    }
}
