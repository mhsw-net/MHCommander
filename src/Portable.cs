using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;

namespace MHCommander;

/// <summary>
/// Phones, tablets and cameras on a cable. They talk MTP (or PTP), which Windows does
/// not mount as a drive: there is no letter, no path, nothing CreateFile can open. They
/// exist only in the shell namespace under "This PC", so everything here goes through
/// the shell - the listing through the Shell.Application automation objects (late bound,
/// so nothing has to be referenced), copying through IFileOperation, which is what
/// Explorer itself uses and which shows its progress and conflict dialogs.
///
/// The panels see such a place as a path of the form <c>mtp:\Galaxy S21\Internal
/// storage\DCIM</c>: the device by its display name, then the folders by theirs - the
/// same names Explorer shows. That is not a path Windows understands, so every caller
/// that would hand it to the file system asks <see cref="IsDevicePath"/> first.
///
/// Shell objects are apartment threaded. Every operation here runs on its own STA thread
/// and finishes before it returns, so the callers (which are off the UI thread already)
/// can stay simple.
/// </summary>
internal static class Portable
{
    public const string Prefix = @"mtp:\";

    /// <summary>Device interface class of Windows Portable Devices - part of every device's parsing name.</summary>
    private const string WpdInterface = "{6ac27878-a6fa-4155-ba85-f98f491d4f33}";

    private const int ssfDRIVES = 17;   // "This PC" for Shell.NameSpace

    public static bool IsDevicePath(string path) =>
        path.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The canonical spelling: backslashes, no slash at the end, <c>.</c> and <c>..</c>
    /// folded. A path that climbs above the device is the device itself.
    /// </summary>
    public static string Normalize(string path)
    {
        var parts = new List<string>();
        foreach (var raw in path.Substring(Prefix.Length).Replace('/', '\\').Split('\\'))
        {
            var part = raw.Trim();
            if (part.Length == 0 || part == ".") continue;
            if (part == "..") { if (parts.Count > 1) parts.RemoveAt(parts.Count - 1); continue; }
            parts.Add(part);
        }
        return Prefix + string.Join("\\", parts);
    }

    /// <summary>The segments after the prefix: device, storage, folders.</summary>
    private static string[] Segments(string path) =>
        Normalize(path).Substring(Prefix.Length).Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>The device on its own - what the drive box selects: <c>mtp:\Galaxy S21</c>.</summary>
    public static string RootOf(string path)
    {
        var segments = Segments(path);
        return segments.Length == 0 ? Prefix : Prefix + segments[0];
    }

    public static string DeviceName(string path)
    {
        var segments = Segments(path);
        return segments.Length == 0 ? string.Empty : segments[0];
    }

    /// <summary>One level up; null at the device itself.</summary>
    public static string? Parent(string path)
    {
        var segments = Segments(path);
        return segments.Length <= 1 ? null : Prefix + string.Join("\\", segments, 0, segments.Length - 1);
    }

    public static string LastName(string path)
    {
        var segments = Segments(path);
        return segments.Length == 0 ? string.Empty : segments[segments.Length - 1];
    }

    public static string Combine(string folder, string name) => Normalize(folder) + "\\" + name;

    /// <summary>The path as it reads in a message - without the scheme.</summary>
    public static string Describe(string path) =>
        IsDevicePath(path) ? Normalize(path).Substring(Prefix.Length) : path;

    // ---- devices ------------------------------------------------------------------------

    /// <summary>A device as "This PC" lists it: its display name and its shell parsing name.</summary>
    public sealed record Device(string Name, string ShellPath);

    /// <summary>What was found last time - the drive box shows it at once while a fresh look runs.</summary>
    private static List<Device> _known = new();

    public static IReadOnlyList<Device> Known
    {
        get { lock (ShellPaths) return _known; }
    }

    /// <summary>The portable devices plugged in right now. Asks the shell, so it takes a moment.</summary>
    public static List<Device> Devices()
    {
        var found = OnSta(() =>
        {
            var devices = new List<Device>();
            var shell = NewShell();
            try
            {
                dynamic pc = shell.NameSpace(ssfDRIVES);
                if (pc == null) return devices;
                foreach (dynamic item in Each(pc.Items()))
                {
                    try
                    {
                        if ((bool)item.IsFileSystem || !(bool)item.IsFolder) continue;
                        string path = item.Path ?? string.Empty;
                        if (path.IndexOf(WpdInterface, StringComparison.OrdinalIgnoreCase) < 0) continue;
                        string name = item.Name ?? string.Empty;
                        if (name.Length == 0 || devices.Any(d => string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase))) continue;
                        devices.Add(new Device(name.Replace('\\', '/'), path));
                    }
                    catch (COMException)
                    {
                        // one device that will not answer does not hide the others
                    }
                }
            }
            finally
            {
                Release(shell);
            }
            return devices;
        });

        lock (ShellPaths)
        {
            _known = found;
            foreach (var d in found) ShellPaths[Prefix + d.Name] = d.ShellPath;
        }
        return found;
    }

    /// <summary>True when the device the path points into is plugged in.</summary>
    public static bool DeviceConnected(string path)
    {
        var name = DeviceName(path);
        return name.Length > 0 && Devices().Any(d => string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    // ---- listing ------------------------------------------------------------------------

    public sealed record Listing(List<FsEntry> Entries, string? Error, bool NotFound, string Free);

    /// <summary>
    /// The content of a device folder. Not found when the device is unplugged or the folder
    /// is not there any more; the error is the shell's when it could not read.
    /// </summary>
    public static Listing List(string path, Action<List<FsEntry>>? partial = null, Func<bool>? cancelled = null)
    {
        path = Normalize(path);
        return OnListingThread(() =>
        {
            var entries = new List<FsEntry>();
            var shell = NewShell();
            try
            {
                dynamic? folder = FolderFor(shell, path, out string? why);
                if (folder == null) return new Listing(entries, why, true, string.Empty);

                // The items come one by one through the enumerator, never by index: a phone
                // hands over the first thousand or so at once and then every further one
                // takes seconds (a Pixel: 30 s each), and FolderItems.Item(i) would start
                // from the beginning every time. What has arrived is shown as it arrives.
                // A timer, not a check in the loop: the loop may be stuck in the enumerator
                // for half a minute, and what came before that must not wait for it.
                var shownCount = 0;
                var finished = false;
                var clock = System.Diagnostics.Stopwatch.StartNew();
                long lastShown = 0;
                using var pulse = partial == null ? null : new System.Threading.Timer(_ =>
                {
                    List<FsEntry> snapshot;
                    lock (entries)
                    {
                        if (finished || entries.Count == shownCount) return;
                        // A long list is handed over less often: the panel rebuilds every row
                        // each time, and with ten thousand rows twice a second that is all the
                        // UI thread would do (a phone with 10 000 photos arriving at 100 a second).
                        var interval = shownCount < 500 ? 0 : shownCount < 3000 ? 1500 : 4000;
                        if (clock.ElapsedMilliseconds - lastShown < interval) return;
                        snapshot = new List<FsEntry>(entries);
                        shownCount = snapshot.Count;
                        lastShown = clock.ElapsedMilliseconds;
                    }
                    partial(snapshot);
                }, null, 150, 400);
                try
                {
                    // The items are read natively (IEnumShellItems, IShellItem2), not through
                    // the automation objects: every late-bound call on a FolderItem cost about
                    // a millisecond of CPU here, six of them an item - a folder of 3 900 photos
                    // took 20 s, the same folder read natively 4 s, as fast as Explorer.
                    // One item per Next, so a device that hands them over slowly still shows
                    // each one as it comes.
                    IEnumShellItems enumerator = EnumeratorFor((object)folder)
                                     ?? throw new COMException("The shell gave no way to list the folder.");
                    var one = new IShellItem2?[1];
                    while (cancelled?.Invoke() != true)
                    {
                        if (enumerator.Next(1, one, out var got) != 0 || got == 0 || one[0] == null) break;
                        var item = one[0]!;
                        one[0] = null;
                        try
                        {
                            var entry = EntryOf(item, path);
                            if (entry != null) lock (entries) entries.Add(entry);
                        }
                        catch (COMException)
                        {
                            // one item the device will not describe does not kill the listing
                        }
                    }
                }
                finally
                {
                    // no partial result after the whole one - the panel would show it as still reading
                    lock (entries) finished = true;
                }
                return new Listing(entries, null, false, FreeText(shell, path));
            }
            catch (COMException ex)
            {
                return new Listing(entries, $"{Describe(path)}: {ex.Message}", false, string.Empty);
            }
            finally
            {
                Release(shell);
            }
        });
    }

    /// <summary>
    /// The name with its extension. FolderItem.Name is the display name, which hides the
    /// extension when Explorer is set to; the parsing name keeps it when the device uses
    /// names for parsing (Windows 10 does - older namespaces used object ids, which are
    /// left alone).
    /// </summary>
    private static string NameOf(object itemObject)
    {
        dynamic item = itemObject;
        return NameFrom((string)(item.Name ?? string.Empty), (string)(item.Path ?? string.Empty));
    }

    private static string NameFrom(string name, string path)
    {
        var last = path.Substring(path.LastIndexOf('\\') + 1);
        if (last.Length > name.Length && last[name.Length] == '.' &&
            last.StartsWith(name, StringComparison.OrdinalIgnoreCase))
            return last;
        return name;
    }

    /// <summary>
    /// The automation Folder as a native enumerator of its items, through its PIDL - the
    /// same id the copy engine is given (see <see cref="IdOf"/>).
    /// </summary>
    private static IEnumShellItems? EnumeratorFor(object folderObject)
    {
        dynamic folder = folderObject;
        object? self = folder.Self;
        var id = self == null ? null : IdOf(self);
        if (id == null) return null;
        var bhid = BHID_EnumItems;
        var iid = typeof(IEnumShellItems).GUID;
        ItemFor(id).BindToHandler(IntPtr.Zero, ref bhid, ref iid, out var raw);
        if (raw == IntPtr.Zero) return null;
        try { return (IEnumShellItems)Marshal.GetObjectForIUnknown(raw); }
        finally { Marshal.Release(raw); }
    }

    /// <summary>
    /// One row from a native shell item - what FolderItem.Name, .Path, .IsFolder and the
    /// System.Size and System.DateModified properties used to give, without the late binding.
    /// </summary>
    private static FsEntry? EntryOf(IShellItem2 item, string folder)
    {
        item.GetDisplayName(SIGDN_PARENTRELATIVE, out var display);
        string parsing;
        try { item.GetDisplayName(SIGDN_DESKTOPABSOLUTEPARSING, out parsing); }
        catch (COMException) { parsing = string.Empty; }
        var name = NameFrom(display ?? string.Empty, parsing ?? string.Empty);
        if (name.Length == 0) return null;

        string? shellPath = PidlOf(item);
        if (shellPath == null && !string.IsNullOrEmpty(parsing)) shellPath = parsing;

        item.GetAttributes(SFGAO_FOLDER, out var attributes);
        // the shell calls a ZIP a folder; on a device it is a file like any other
        var isDir = (attributes & SFGAO_FOLDER) != 0 && !name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
        var full = folder + "\\" + name;
        if (isDir && shellPath != null) lock (ShellPaths) ShellPaths[full] = shellPath;

        long size = 0;
        if (!isDir)
        {
            var key = PKEY_Size;
            try { item.GetUInt64(ref key, out var u); size = (long)Math.Min(u, long.MaxValue); }
            catch (COMException) { /* the device does not say */ }
        }

        // the property is UTC, as Explorer's "Date modified" column has it
        var modified = default(DateTime);
        var dateKey = PKEY_DateModified;
        try
        {
            item.GetFileTime(ref dateKey, out var ft);
            var utc = DateTime.FromFileTimeUtc(ft);
            if (utc.Year > 1980) modified = utc.ToLocalTime();
        }
        catch (Exception ex) when (ex is COMException or ArgumentOutOfRangeException) { /* no date, then */ }

        var (namePart, extPart) = isDir ? (name, string.Empty) : FsEntry.Split(name);
        return new FsEntry
        {
            DisplayName = name,
            FullPath = full,
            NamePart = namePart,
            ExtPart = extPart,
            IsDir = isDir,
            Size = size,
            Modified = modified,
            ShellPath = shellPath
        };
    }

    /// <summary>The absolute PIDL of a native shell item, as the text <see cref="ItemFor"/> takes back.</summary>
    private static string? PidlOf(IShellItem2 item)
    {
        var pidl = IntPtr.Zero;
        try
        {
            if (SHGetIDListFromObject(item, out pidl) != 0 || pidl == IntPtr.Zero) return null;
            return PidlText(pidl);
        }
        finally
        {
            if (pidl != IntPtr.Zero) ILFree(pidl);
        }
    }

    /// <summary>Free space of the storage the folder is on, as Explorer shows it on the storage tile.</summary>
    private static string FreeText(object shell, string path)
    {
        var segments = Segments(path);
        if (segments.Length < 2) return string.Empty;
        try
        {
            dynamic? storage = FolderFor(shell, Prefix + segments[0] + "\\" + segments[1], out string? _);
            if (storage == null) return string.Empty;
            dynamic self = storage.Self;
            object? free = self.ExtendedProperty("System.FreeSpace");
            object? total = self.ExtendedProperty("System.Capacity");
            if (free == null || total == null) return string.Empty;
            var f = Convert.ToInt64(free);
            var t = Convert.ToInt64(total);
            return t > 0 ? $"{Format.Bytes(f)} free of {Format.Bytes(t)}" : string.Empty;
        }
        catch
        {
            return string.Empty;   // a device that does not say is no reason to fail the listing
        }
    }

    // ---- finding a folder -----------------------------------------------------------------

    /// <summary>
    /// Shell parsing names of the device folders seen so far, by panel path. A folder
    /// found this way opens in one call; otherwise the way to it is walked from "This PC",
    /// one listing per level.
    /// </summary>
    private static readonly Dictionary<string, string> ShellPaths = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The shell Folder for a panel path, or null with the reason.</summary>
    private static object? FolderFor(object shellObject, string path, out string? why)
    {
        dynamic shell = shellObject;
        why = null;
        var segments = Segments(path);
        if (segments.Length == 0) { why = "No device named."; return null; }

        string? known;
        lock (ShellPaths) ShellPaths.TryGetValue(path, out known);
        if (known != null && !known.StartsWith(PidlPrefix, StringComparison.Ordinal))
        {
            try
            {
                dynamic? direct = shell.NameSpace(known);
                if (direct != null) return direct;
            }
            catch (COMException)
            {
                // the quick way failed - walk
            }
        }

        dynamic? folder = shell.NameSpace(ssfDRIVES);
        if (folder == null) { why = "The shell has no This PC."; return null; }

        var sofar = Prefix;
        for (var level = 0; level < segments.Length; level++)
        {
            sofar = level == 0 ? Prefix + segments[0] : sofar + "\\" + segments[level];
            dynamic? item = FindItem((object)folder, segments[level], device: level == 0);
            if (item == null)
            {
                why = level == 0
                    ? $"{segments[0]} is not connected - plug it in and unlock it."
                    : $"{Describe(sofar)} is not on the device any more.";
                return null;
            }
            try
            {
                string shellPath = item.Path ?? string.Empty;
                if (shellPath.Length > 0) lock (ShellPaths) ShellPaths[sofar] = shellPath;
            }
            catch (COMException) { /* no parsing name - walked next time too */ }

            dynamic? next = item.GetFolder;
            if (next == null) { why = $"{Describe(sofar)} is not a folder."; return null; }
            folder = next;
        }
        return folder;
    }

    /// <summary>
    /// The items of a shell FolderItems collection through its enumerator. Count and
    /// Item(i) are not used: on a portable device each Item(i) walks from the start,
    /// which makes a folder of two thousand photos quadratic.
    /// </summary>
    private static IEnumerable<object> Each(object itemsObject)
    {
        if (itemsObject is not System.Collections.IEnumerable items) yield break;
        foreach (var item in items)
            if (item != null) yield return item;
    }

    private static object? FindItem(object folderObject, string name, bool device)
    {
        dynamic folder = folderObject;
        foreach (dynamic item in Each(folder.Items()))
        {
            try
            {
                if (device)
                {
                    if ((bool)item.IsFileSystem) continue;
                    string path = item.Path ?? string.Empty;
                    if (path.IndexOf(WpdInterface, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    string deviceName = (item.Name ?? string.Empty).Replace('\\', '/');
                    if (string.Equals(deviceName, name, StringComparison.OrdinalIgnoreCase)) return item;
                }
                else if (string.Equals(NameOf(item), name, StringComparison.OrdinalIgnoreCase)
                         || string.Equals((string)(item.Name ?? string.Empty), name, StringComparison.OrdinalIgnoreCase))
                {
                    return item;
                }
            }
            catch (COMException)
            {
                // an item that will not say its name is not the one
            }
        }
        return null;
    }

    /// <summary>The shell parsing name of a device folder, or null when it is not there.</summary>
    public static string? ResolveFolder(string path)
    {
        path = Normalize(path);
        return OnSta(() =>
        {
            var shell = NewShell();
            try
            {
                dynamic? folder = FolderFor(shell, path, out string? _);
                if (folder == null) return null;
                dynamic? self = folder.Self;
                string? id = self == null ? null : IdOf(self) ?? (string?)self.Path;
                if (string.IsNullOrEmpty(id))
                    lock (ShellPaths) ShellPaths.TryGetValue(path, out id);
                return id;
            }
            finally
            {
                Release(shell);
            }
        });
    }

    /// <summary>The shell parsing name of a file or folder on a device, or null when it is not there.</summary>
    public static string? ResolveItem(string path)
    {
        path = Normalize(path);
        var parent = Parent(path);
        if (parent == null) return ResolveFolder(path);
        var name = LastName(path);
        return OnSta(() =>
        {
            var shell = NewShell();
            try
            {
                dynamic? folder = FolderFor(shell, parent, out string? _);
                dynamic? item = folder == null ? null : FindItem(folder, name, device: false);
                return item == null ? null : IdOf(item) ?? (string?)item.Path;
            }
            finally
            {
                Release(shell);
            }
        });
    }

    // ---- copying, deleting, creating ----------------------------------------------------------

    public sealed record Outcome(bool Aborted, string? Error)
    {
        public bool Done => !Aborted && Error == null;
    }

    /// <summary>
    /// Copies or moves the items (shell parsing names - a plain path does for a file on
    /// a disk) into the destination folder, under a new name when one is given and there
    /// is one item. Runs to the end, with the shell's own progress and conflict dialogs
    /// owned by <paramref name="owner"/>; a Cancel there comes back as Aborted.
    /// </summary>
    /// <param name="itemDone">
    /// Called on the device thread each time the shell has finished one item - its id (as
    /// <see cref="IdOf"/> spells it, when the shell can say) and the name it got at the
    /// destination. Items inside a copied folder are reported too; the caller ignores what
    /// it did not hand over. A skipped item is not reported.
    /// </param>
    public static Outcome Transfer(IntPtr owner, IReadOnlyList<string> items, string destination, string? newName, bool move,
                                   Action<string?, string?>? itemDone = null)
        => Perform(owner, (op, dest) =>
        {
            foreach (var item in items)
            {
                var source = ItemFor(item);
                if (move) op.MoveItem(source, dest!, newName, IntPtr.Zero);
                else op.CopyItem(source, dest!, newName, IntPtr.Zero);
            }
        }, destination, sink: itemDone == null ? null : new ProgressSink(itemDone));

    /// <summary>
    /// Deletes the items for good - a device has no recycle bin. The caller has asked
    /// already, so the shell's own "permanently delete?" question is switched off.
    /// </summary>
    public static Outcome Delete(IntPtr owner, IReadOnlyList<string> items)
        => Perform(owner, (op, _) =>
        {
            foreach (var item in items) op.DeleteItem(ItemFor(item), IntPtr.Zero);
        }, null, FOF_NOCONFIRMATION);

    /// <summary>A new folder inside the destination.</summary>
    public static Outcome CreateFolder(IntPtr owner, string destination, string name)
        => Perform(owner, (op, dest) => op.NewItem(dest!, FILE_ATTRIBUTE_DIRECTORY, name, null, IntPtr.Zero), destination);

    private static Outcome Perform(IntPtr owner, Action<IFileOperation, IShellItem?> queue, string? destination,
                                   uint extraFlags = 0, IFileOperationProgressSink? sink = null)
    {
        return OnSta(() =>
        {
            IFileOperation? op = null;
            try
            {
                op = (IFileOperation)Activator.CreateInstance(Type.GetTypeFromCLSID(CLSID_FileOperation))!;
                op.SetOwnerWindow(owner);
                op.SetOperationFlags(FOF_NOCONFIRMMKDIR | FOFX_NOMINIMIZEBOX | FOFX_SHOWELEVATIONPROMPT | extraFlags);
                if (sink != null) op.Advise(sink, out _);   // the operation object goes away with its sink
                var dest = destination == null ? null : ItemFor(destination);
                queue(op, dest);
                op.PerformOperations();
                return new Outcome(op.GetAnyOperationsAborted(), null);
            }
            catch (COMException ex) when ((uint)ex.ErrorCode == COPYENGINE_E_USER_CANCELLED || (uint)ex.ErrorCode == E_ABORT)
            {
                return new Outcome(true, null);
            }
            catch (Exception ex) when (ex is COMException or FileNotFoundException or UnauthorizedAccessException or InvalidCastException)
            {
                var aborted = false;
                try { aborted = op?.GetAnyOperationsAborted() ?? false; } catch { /* the operation is gone */ }
                // "The system cannot find the file specified. (Exception from HRESULT: 0x80070002)" - the
                // first sentence is the message, the bracket is for programmers
                var message = ex.Message;
                var bracket = message.IndexOf(" (", StringComparison.Ordinal);
                if (bracket > 0) message = message.Substring(0, bracket);
                return new Outcome(aborted, aborted ? null : message.TrimEnd('.', ' '));
            }
            finally
            {
                if (op != null) Marshal.FinalReleaseComObject(op);
            }
        });
    }

    /// <summary>
    /// The id of a shell automation item that the copy engine can take back: its absolute
    /// PIDL, as text. The parsing names a phone reports (<c>::{20D04FE0-…}\\?\usb#…\SID-{…}\{object id}</c>)
    /// are not accepted by SHCreateItemFromParsingName below the device itself
    /// (E_INVALIDARG on a Pixel and a HONOR alike), the PIDL always is.
    /// </summary>
    private const string PidlPrefix = "pidl:";

    private static string? IdOf(object itemObject)
    {
        // a FolderItem answers to IPersistFolder2 (and IParentAndItem), not to IPersistIDList
        if (itemObject is not IPersistFolder2 persist) return null;
        var pidl = IntPtr.Zero;
        try
        {
            persist.GetCurFolder(out pidl);
            return pidl == IntPtr.Zero ? null : PidlText(pidl);
        }
        catch (COMException)
        {
            return null;
        }
        finally
        {
            if (pidl != IntPtr.Zero) ILFree(pidl);
        }
    }

    private static string? PidlText(IntPtr pidl)
    {
        var size = (int)ILGetSize(pidl);
        if (size <= 0) return null;
        var bytes = new byte[size];
        Marshal.Copy(pidl, bytes, 0, size);
        return PidlPrefix + Convert.ToBase64String(bytes);
    }

    /// <summary>A shell item for an id from <see cref="IdOf"/>, or for a parsing name - a plain path does for a disk.</summary>
    private static IShellItem ItemFor(string id)
    {
        var iid = typeof(IShellItem).GUID;
        if (!id.StartsWith(PidlPrefix, StringComparison.Ordinal))
            return SHCreateItemFromParsingName(id, IntPtr.Zero, ref iid);

        var bytes = Convert.FromBase64String(id.Substring(PidlPrefix.Length));
        var pidl = Marshal.AllocCoTaskMem(bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, pidl, bytes.Length);
            return SHCreateItemFromIDList(pidl, ref iid);
        }
        finally
        {
            Marshal.FreeCoTaskMem(pidl);
        }
    }

    // ---- plumbing -------------------------------------------------------------------------

    private static dynamic NewShell()
    {
        var type = Type.GetTypeFromProgID("Shell.Application")
                   ?? throw new InvalidOperationException("The Windows shell automation objects are not registered.");
        return Activator.CreateInstance(type)!;
    }

    /// <summary>
    /// Nothing is released by hand. Two listings on two threads share one runtime wrapper
    /// of the shell objects, and a ReleaseComObject from the one that finished first -
    /// even a single one - broke the other ("COM object that has been separated from its
    /// underlying RCW", seen when sorting or when a copy reloaded the panel during a read).
    /// The wrappers go with the garbage collector, which is soon enough.
    /// </summary>
    private static void Release(object? com)
    {
        _ = com;
    }

    /// <summary>
    /// Runs the work on one of the two device threads and waits for it. Threads that are
    /// kept alive, on purpose: the shell hands the same objects of a phone to every thread
    /// that asks, and when a thread that had used them exits, the runtime releases its
    /// wrappers under the others ("COM object that has been separated from its underlying
    /// RCW" - seen when a read was cancelled by sorting or by a reload after a copy). Two
    /// lanes, so a copy does not wait for a listing that takes a minute: listings on one,
    /// copies, deletes, lookups and the device list on the other. Shell objects are
    /// apartment objects, hence STA; a blocking wait on an STA thread pumps, which the
    /// copy engine's dialog needs.
    /// </summary>
    private static T OnSta<T>(Func<T> work) => Operations.Run(work);

    private static T OnListingThread<T>(Func<T> work) => Listings.Run(work);

    private static readonly Lane Listings = new("Portable device listing");
    private static readonly Lane Operations = new("Portable device");

    /// <summary>One STA thread and a queue of jobs for it, started on first use, never ended.</summary>
    private sealed class Lane
    {
        private readonly string _name;
        private readonly object _lock = new();
        private readonly Queue<Action> _jobs = new();
        private readonly AutoResetEvent _wake = new(false);
        private Thread? _thread;

        public Lane(string name) => _name = name;

        public T Run<T>(Func<T> work)
        {
            if (Thread.CurrentThread == _thread) return work();   // from inside another job - FreeText within List

            T result = default!;
            Exception? failure = null;
            using var done = new ManualResetEventSlim(false);
            lock (_lock)
            {
                _jobs.Enqueue(() =>
                {
                    try { result = work(); }
                    catch (Exception ex) { failure = ex; }
                    finally { done.Set(); }
                });
                if (_thread == null)
                {
                    _thread = new Thread(Pump) { IsBackground = true, Name = _name };
                    _thread.SetApartmentState(ApartmentState.STA);
                    _thread.Start();
                }
            }
            _wake.Set();
            done.Wait();
            if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
            return result;
        }

        private void Pump()
        {
            while (true)
            {
                Action? job = null;
                lock (_lock)
                {
                    if (_jobs.Count > 0) job = _jobs.Dequeue();
                }
                if (job == null) { _wake.WaitOne(); continue; }
                job();
            }
        }
    }

    // ---- native ---------------------------------------------------------------------------

    private static readonly Guid CLSID_FileOperation = new("3ad05575-8857-4850-9277-11b85bdb8e09");

    private const uint FOF_NOCONFIRMATION = 0x0010;
    private const uint FOF_NOCONFIRMMKDIR = 0x0200;
    private const uint FOFX_SHOWELEVATIONPROMPT = 0x00040000;
    private const uint FOFX_NOMINIMIZEBOX = 0x01000000;
    private const uint FILE_ATTRIBUTE_DIRECTORY = 0x10;
    private const uint COPYENGINE_E_USER_CANCELLED = 0x80270000;
    private const uint E_ABORT = 0x80004004;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    [return: MarshalAs(UnmanagedType.Interface)]
    private static extern IShellItem SHCreateItemFromParsingName(string path, IntPtr bindContext, ref Guid riid);

    [DllImport("shell32.dll", PreserveSig = false)]
    [return: MarshalAs(UnmanagedType.Interface)]
    private static extern IShellItem SHCreateItemFromIDList(IntPtr pidl, ref Guid riid);

    [DllImport("shell32.dll")]
    private static extern int SHGetIDListFromObject([MarshalAs(UnmanagedType.IUnknown)] object item, out IntPtr pidl);

    private static readonly Guid BHID_EnumItems = new("94f60519-2850-4924-aa5a-d15e84868039");
    private const uint SIGDN_PARENTRELATIVE = 0x80080001;           // FolderItem.Name
    private const uint SIGDN_DESKTOPABSOLUTEPARSING = 0x80028000;   // FolderItem.Path
    private const uint SFGAO_FOLDER = 0x20000000;
    private static readonly PROPERTYKEY PKEY_Size = new(new Guid("b725f130-47ef-101a-a5f1-02608c9eebac"), 12);
    private static readonly PROPERTYKEY PKEY_DateModified = new(new Guid("b725f130-47ef-101a-a5f1-02608c9eebac"), 14);

    [StructLayout(LayoutKind.Sequential)]
    private struct PROPERTYKEY
    {
        public Guid FormatId;
        public uint PropertyId;
        public PROPERTYKEY(Guid formatId, uint propertyId) { FormatId = formatId; PropertyId = propertyId; }
    }

    /// <summary>IShellItem2 - IShellItem's members first, then its own. The order is the vtable.</summary>
    [ComImport, Guid("7e9fb0d3-919f-4307-ab2e-9b1860310c93"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem2
    {
        void BindToHandler(IntPtr bindContext, ref Guid bhid, ref Guid riid, out IntPtr result);
        void GetParent(out IntPtr parent);
        void GetDisplayName(uint form, [MarshalAs(UnmanagedType.LPWStr)] out string name);
        void GetAttributes(uint mask, out uint attributes);
        void Compare(IntPtr other, uint hint, out int order);
        void GetPropertyStore(int flags, ref Guid riid, out IntPtr store);
        void GetPropertyStoreWithCreateObject(int flags, IntPtr createObject, ref Guid riid, out IntPtr store);
        void GetPropertyStoreForKeys(IntPtr keys, uint count, int flags, ref Guid riid, out IntPtr store);
        void GetPropertyDescriptionList(ref PROPERTYKEY key, ref Guid riid, out IntPtr list);
        void Update(IntPtr bindContext);
        void GetProperty(ref PROPERTYKEY key, IntPtr value);
        void GetCLSID(ref PROPERTYKEY key, out Guid clsid);
        void GetFileTime(ref PROPERTYKEY key, out long fileTime);
        void GetInt32(ref PROPERTYKEY key, out int value);
        void GetString(ref PROPERTYKEY key, [MarshalAs(UnmanagedType.LPWStr)] out string value);
        void GetUInt32(ref PROPERTYKEY key, out uint value);
        void GetUInt64(ref PROPERTYKEY key, out ulong value);
        void GetBool(ref PROPERTYKEY key, out int value);
    }

    /// <summary>What the copy engine tells as it goes. The order of the members is the vtable.</summary>
    [ComImport, Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IFileOperationProgressSink
    {
        void StartOperations();
        void FinishOperations(int result);
        void PreRenameItem(uint flags, IntPtr item, [MarshalAs(UnmanagedType.LPWStr)] string? newName);
        void PostRenameItem(uint flags, IntPtr item, [MarshalAs(UnmanagedType.LPWStr)] string? newName, int result, IntPtr created);
        void PreMoveItem(uint flags, IntPtr item, IntPtr destination, [MarshalAs(UnmanagedType.LPWStr)] string? newName);
        void PostMoveItem(uint flags, IntPtr item, IntPtr destination, [MarshalAs(UnmanagedType.LPWStr)] string? newName, int result, IntPtr created);
        void PreCopyItem(uint flags, IntPtr item, IntPtr destination, [MarshalAs(UnmanagedType.LPWStr)] string? newName);
        void PostCopyItem(uint flags, IntPtr item, IntPtr destination, [MarshalAs(UnmanagedType.LPWStr)] string? newName, int result, IntPtr created);
        void PreDeleteItem(uint flags, IntPtr item);
        void PostDeleteItem(uint flags, IntPtr item, int result, IntPtr created);
        void PreNewItem(uint flags, IntPtr destination, [MarshalAs(UnmanagedType.LPWStr)] string? newName);
        void PostNewItem(uint flags, IntPtr destination, [MarshalAs(UnmanagedType.LPWStr)] string? newName,
                         [MarshalAs(UnmanagedType.LPWStr)] string? template, uint attributes, int result, IntPtr created);
        void UpdateProgress(uint total, uint done);
        void ResetTimer();
        void PauseTimer();
        void ResumeTimer();
    }

    /// <summary>
    /// Passes on every item the copy engine has finished. The items come as raw pointers
    /// (no wrapper per file of a big folder); the PIDL is read from them and that is all.
    /// Nothing may throw out of here - it would land in the shell.
    /// </summary>
    [ComVisible(true)]
    private sealed class ProgressSink : IFileOperationProgressSink
    {
        private const int COPYENGINE_S_USER_IGNORED = 0x00270005;   // the user chose Skip
        private readonly Action<string?, string?> _done;

        public ProgressSink(Action<string?, string?> done) => _done = done;

        public void PostCopyItem(uint flags, IntPtr item, IntPtr destination, string? newName, int result, IntPtr created) => Report(item, newName, result);
        public void PostMoveItem(uint flags, IntPtr item, IntPtr destination, string? newName, int result, IntPtr created) => Report(item, newName, result);

        private void Report(IntPtr item, string? newName, int result)
        {
            if (result < 0 || result == COPYENGINE_S_USER_IGNORED) return;
            try
            {
                string? id = null;
                var pidl = IntPtr.Zero;
                if (item != IntPtr.Zero && SHGetIDListFromObject(item, out pidl) == 0 && pidl != IntPtr.Zero)
                {
                    try { id = PidlText(pidl); }
                    finally { ILFree(pidl); }
                }
                _done(id, newName);
            }
            catch
            {
                // a lost tick only leaves a mark on - the end of the operation clears them anyway
            }
        }

        public void StartOperations() { }
        public void FinishOperations(int result) { }
        public void PreRenameItem(uint flags, IntPtr item, string? newName) { }
        public void PostRenameItem(uint flags, IntPtr item, string? newName, int result, IntPtr created) { }
        public void PreMoveItem(uint flags, IntPtr item, IntPtr destination, string? newName) { }
        public void PreCopyItem(uint flags, IntPtr item, IntPtr destination, string? newName) { }
        public void PreDeleteItem(uint flags, IntPtr item) { }
        public void PostDeleteItem(uint flags, IntPtr item, int result, IntPtr created) { }
        public void PreNewItem(uint flags, IntPtr destination, string? newName) { }
        public void PostNewItem(uint flags, IntPtr destination, string? newName, string? template, uint attributes, int result, IntPtr created) { }
        public void UpdateProgress(uint total, uint done) { }
        public void ResetTimer() { }
        public void PauseTimer() { }
        public void ResumeTimer() { }
    }

    [DllImport("shell32.dll", EntryPoint = "SHGetIDListFromObject")]
    private static extern int SHGetIDListFromObject(IntPtr item, out IntPtr pidl);

    [ComImport, Guid("70629033-e363-4a28-a567-0db78006e6d7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEnumShellItems
    {
        [PreserveSig]
        int Next(uint count, [Out, MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.Interface, SizeParamIndex = 0)] IShellItem2?[] items, out uint fetched);
        void Skip(uint count);
        void Reset();
        void Clone(out IEnumShellItems copy);
    }

    [DllImport("shell32.dll")]
    private static extern uint ILGetSize(IntPtr pidl);

    [DllImport("shell32.dll")]
    private static extern void ILFree(IntPtr pidl);

    /// <summary>
    /// What a Shell.Application FolderItem (and Folder) answers to - GetCurFolder is the
    /// way to its absolute PIDL. The order of the members is the vtable.
    /// </summary>
    [ComImport, Guid("1ac3d9f0-175c-11d1-95be-00609797ea4f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPersistFolder2
    {
        void GetClassID(out Guid classId);
        void Initialize(IntPtr pidl);
        void GetCurFolder(out IntPtr pidl);
    }

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        void BindToHandler(IntPtr bindContext, ref Guid bhid, ref Guid riid, out IntPtr result);
        void GetParent(out IShellItem parent);
        void GetDisplayName(uint form, [MarshalAs(UnmanagedType.LPWStr)] out string name);
        void GetAttributes(uint mask, out uint attributes);
        void Compare(IShellItem other, uint hint, out int order);
    }

    /// <summary>Explorer's copy engine. The order of the members is the vtable - do not sort them.</summary>
    [ComImport, Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOperation
    {
        void Advise([MarshalAs(UnmanagedType.Interface)] IFileOperationProgressSink sink, out uint cookie);
        void Unadvise(uint cookie);
        void SetOperationFlags(uint flags);
        void SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)] string message);
        void SetProgressDialog(IntPtr dialog);
        void SetProperties(IntPtr properties);
        void SetOwnerWindow(IntPtr owner);
        void ApplyPropertiesToItem(IShellItem item);
        void ApplyPropertiesToItems(IntPtr items);
        void RenameItem(IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string newName, IntPtr sink);
        void RenameItems(IntPtr items, [MarshalAs(UnmanagedType.LPWStr)] string newName);
        void MoveItem(IShellItem item, IShellItem destination, [MarshalAs(UnmanagedType.LPWStr)] string? newName, IntPtr sink);
        void MoveItems(IntPtr items, IShellItem destination);
        void CopyItem(IShellItem item, IShellItem destination, [MarshalAs(UnmanagedType.LPWStr)] string? newName, IntPtr sink);
        void CopyItems(IntPtr items, IShellItem destination);
        void DeleteItem(IShellItem item, IntPtr sink);
        void DeleteItems(IntPtr items);
        void NewItem(IShellItem destination, uint attributes, [MarshalAs(UnmanagedType.LPWStr)] string name,
                     [MarshalAs(UnmanagedType.LPWStr)] string? template, IntPtr sink);
        void PerformOperations();
        [return: MarshalAs(UnmanagedType.Bool)]
        bool GetAnyOperationsAborted();
    }
}
