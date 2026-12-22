using System.Collections.Concurrent;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;

namespace MHCommander;

/// <summary>What to do with a file that is already at the destination.</summary>
internal enum Conflict { Ask, Overwrite, Skip, Cancel }

/// <summary>
/// F5. Copying is done by CopyFileEx rather than through the shell: it reports progress
/// byte by byte, can be cancelled, and on Windows 8 and up it hands the work to the
/// server when both sides live on the same share (SMB copy offload).
///
/// The job runs on a worker thread and only ever writes counters - the progress window
/// reads them on a timer. Nothing here touches a control, and the conflict question is
/// the one exception: it goes back to the UI through <see cref="AskConflict"/>.
/// </summary>
internal sealed class CopyJob
{
    private readonly List<FsEntry> _sources;
    private readonly string _target;
    private readonly bool _parallel;

    /// <summary>Shared with every CopyFileEx call - setting it to 1 stops them all.</summary>
    private int _cancel;

    private long _doneBytes;
    private long _passedBytes;   // of files skipped or failed - they will never be copied
    private int _doneFiles;
    private int _skipped;
    private int _renamed;
    private int _copied;      // files that are provably at the other end (or in the archive)
    private int _problems;    // every Fail, also past the 50 that are kept as text
    private readonly Dictionary<string, string> _emptiedTo = new(StringComparer.OrdinalIgnoreCase);   // source folder -> its destination
    private readonly HashSet<string> _notMade = new(StringComparer.OrdinalIgnoreCase);                // destination folders that could not be created
    private readonly List<string> _emptied = new();           // source folders to remove after a move
    private readonly ConcurrentBag<string> _moved = new();    // sources whose copy is safely there
    private Conflict _standing = Conflict.Ask;   // "do this for all the rest"
    private readonly object _askLock = new();

    /// <summary>
    /// Answers given for one destination by the same-volume rename that then could not
    /// replace the file (it was open elsewhere): the copy path takes the answer from here
    /// instead of asking the same question a second time.
    /// </summary>
    private readonly ConcurrentDictionary<string, Conflict> _settled = new(StringComparer.OrdinalIgnoreCase);

    public CopyJob(List<FsEntry> sources, string target, bool parallel, bool move = false)
    {
        _sources = sources;
        _target = target;
        _parallel = parallel;
        Move = move;

        // One slot per copying thread. The progress window draws a line for each, so
        // that a parallel run looks like one - several files moving at the same time.
        // Not tied to the processor count: the workers wait on the network or the disk,
        // not on the CPU - a share answers eight requests as easily on two cores as on
        // sixteen. The same eight the network delete uses.
        Workers = parallel ? ParallelWorkers : 1;
        Slots = new CopySlot[Workers];
        for (var i = 0; i < Slots.Length; i++) Slots[i] = new CopySlot();
    }

    /// <summary>
    /// Alt+F5: the same walk, but everything goes into one ZIP file instead of a folder.
    /// One stream to write, so one worker; the progress window, the background and the
    /// summary are the copy's own.
    /// </summary>
    public CopyJob(List<FsEntry> sources, string archive)
    {
        _sources = sources;
        Archive = archive;
        _target = Path.GetDirectoryName(archive) ?? archive;
        Workers = 1;
        Slots = new CopySlot[Workers];
        for (var i = 0; i < Slots.Length; i++) Slots[i] = new CopySlot();
    }

    // ---- what the progress window reads ---------------------------------------------

    public long TotalBytes { get; private set; }
    public int TotalFiles { get; private set; }
    public long DoneBytes => Interlocked.Read(ref _doneBytes);
    public int DoneFiles => _doneFiles;

    /// <summary>What still has to go across. Skipped and failed files are not waited for.</summary>
    public long LeftBytes => Math.Max(0, TotalBytes - DoneBytes - Interlocked.Read(ref _passedBytes));

    /// <summary>How many files are copied at once - one unless Parallel was ticked.</summary>
    public int Workers { get; }

    /// <summary>What each copying thread has in its hands right now. Read by the window.</summary>
    public CopySlot[] Slots { get; }
    public int Skipped => _skipped;
    public bool Cancelled => _cancel != 0;
    public bool Parallel => _parallel;

    /// <summary>F6 rather than F5 - the source is gone once the file is at the other end.</summary>
    public bool Move { get; }

    /// <summary>The ZIP file of Alt+F5; null for a copy or a move.</summary>
    public string? Archive { get; }

    /// <summary>What the job does, for titles and the status line.</summary>
    public string Verb => Archive != null ? "Packing" : Move ? "Moving" : "Copying";

    /// <summary>Items renamed straight across on the same volume, without moving a byte.</summary>
    public int Renamed => _renamed;

    /// <summary>Files that arrived - counted where the copy succeeded, not worked out from the other counters.</summary>
    public int Copied => _copied;

    /// <summary>How many things went wrong; <see cref="Errors"/> keeps only the first 50 of them.</summary>
    public int Problems => _problems;

    /// <summary>A single item can go under a different name - that is what F6 rename is.</summary>
    public string? RenameTo { get; set; }
    public List<string> Errors { get; } = new();

    /// <summary>Asked on the UI thread when a file is already there. Set by the caller.</summary>
    public Func<string, Conflict>? AskConflict { get; set; }

    /// <summary>
    /// Asked once the tree has been counted, with the bytes about to be written. False
    /// stops the job before the first file - the caller has found the destination too full.
    /// </summary>
    public Func<long, bool>? AskSpace { get; set; }

    /// <summary>The folder everything lands in.</summary>
    public string Target => _target;

    /// <summary>Stops the job, a paused one too.</summary>
    public void Cancel()
    {
        Interlocked.Exchange(ref _cancel, 1);
        _go.Set();
    }

    private volatile int _found;         // files seen while the tree is counted
    private volatile int _foldersMade;
    private volatile int _foldersToMake;

    /// <summary>
    /// What the job does before the first file moves; null once files are going. Over a busy
    /// network this can take minutes, and 0 % alone looks like a job that never started.
    /// </summary>
    public string? Stage =>
        TotalFiles == 0 ? string.Format(System.Globalization.CultureInfo.CurrentCulture, "Counting files... {0:N0}", _found)
        : _foldersMade < _foldersToMake ? string.Format(System.Globalization.CultureInfo.CurrentCulture,
            "Creating folders... {0:N0} of {1:N0}", _foldersMade, _foldersToMake)
        : null;

    // ---- pause ----------------------------------------------------------------------

    /// <summary>Open while the job may run. Every thread of it passes through <see cref="GoOn"/>.</summary>
    private readonly ManualResetEventSlim _go = new(true);
    private readonly System.Diagnostics.Stopwatch _pausedFor = new();

    /// <summary>Held by the user. A cancelled job is not paused any more, it is stopping.</summary>
    public bool Paused => !_go.IsSet && !Cancelled;

    /// <summary>How long the job has stood still so far - the speed is counted without it.</summary>
    public TimeSpan PausedFor => _pausedFor.Elapsed;

    /// <summary>
    /// Holds the job where it is, in the middle of a file too: CopyFileEx waits inside its
    /// progress callback, so nothing is copied twice afterwards. The file being written stays
    /// open meanwhile. UI thread only, like <see cref="Resume"/>.
    /// </summary>
    public void Pause()
    {
        if (Cancelled) return;
        _pausedFor.Start();
        _go.Reset();
    }

    public void Resume()
    {
        _pausedFor.Stop();
        _go.Set();
    }

    /// <summary>Waits out a pause. False when the job is to stop.</summary>
    private bool GoOn()
    {
        // in steps: a Cancel that slips in just before the Reset of a Pause is still heard
        while (!Cancelled && !_go.Wait(250)) { }
        return !Cancelled;
    }

    // ---- the work -------------------------------------------------------------------

    /// <summary>
    /// Runs the whole job. Worker thread only. The computer is kept from falling asleep
    /// while it runs: a notebook on Wi-Fi went to sleep in the middle of a copy to a share,
    /// and the copy came back to a dead connection. A closed lid or Start > Sleep still
    /// wins - that is what <see cref="WaitForNetwork"/> is for.
    /// </summary>
    public void Run()
    {
        // per thread, and this thread lives until the last worker is joined
        SetThreadExecutionState(ES_CONTINUOUS | ES_SYSTEM_REQUIRED);
        try
        {
            RunJob();
        }
        catch (Exception ex)
        {
            // nothing is expected here - but swallowed by the task it ended as a quiet
            // "Copied k of N" with no word of what happened
            Fail("Stopped: " + ex.Message);
            Cancel();
        }
        finally
        {
            SetThreadExecutionState(ES_CONTINUOUS);
        }
    }

    private void RunJob()
    {
        if (Archive != null) { RunPack(Archive); return; }

        var files = new List<(string From, string To, long Size)>();
        var folders = new List<string>();

        foreach (var source in _sources)
        {
            if (!GoOn()) return;
            var destination = Destination(source);

            // A move inside one volume is a rename: the directory entry changes and not a
            // single byte is read. A folder with 10 GB in it goes across instantly.
            if (Move && SameVolume(source.FullPath, _target) && Rename(source, destination)) continue;

            // A junction or a folder symlink moved to another drive would be copied through
            // and then emptied through - the real folder it points to would lose everything.
            if (Move && source.IsDir && IsLink(source.FullPath))
            {
                Fail($"{source.DisplayName}: a link to another folder - it can be moved within its drive, not across");
                continue;
            }

            // The same item under another case of its name - nothing to copy, and the
            // "already there" question would be about the item itself.
            if (SamePath(source.FullPath, destination))
            {
                Fail($"{source.DisplayName}: it would land on itself");
                continue;
            }

            if (source.IsDir) Collect(source.FullPath, destination, folders, files);
            else files.Add((source.FullPath, destination, SizeOf(source.FullPath)));
        }

        TotalFiles = files.Count;
        TotalBytes = files.Sum(f => f.Size);

        // now the size is known, the destination can be asked whether it has the room
        if (TotalBytes > 0 && AskSpace != null && !AskSpace(TotalBytes)) { Cancel(); return; }

        // The tree goes up first - a parallel run would otherwise race on the same folder
        folders.Sort((a, b) => a.Length.CompareTo(b.Length));
        _foldersToMake = folders.Count;
        foreach (var folder in folders)
        {
            if (!GoOn()) return;   // nothing has been copied yet, so a move has nothing to clear either
            MakeDirectory(folder);
            _foldersMade++;
        }

        if (_parallel)
        {
            // Many small files over SMB or onto a stick are limited by the round trip per
            // file, not by throughput; a handful of workers hides that latency. On one
            // local disk the same trick only makes the heads seek, so it stays a choice.
            //
            // Own threads, not the thread pool: Task.WaitAll runs a task that has not started
            // yet inline on the waiting thread. With few cores the pool has no spare thread
            // at that moment, so the inlined worker emptied the whole queue alone while the
            // others never got to start - thousands of files went across one at a time.
            var queue = new ConcurrentQueue<(string From, string To, long Size)>(files);
            var workers = new Thread[Workers];
            for (var i = 0; i < workers.Length; i++)
            {
                var slot = Slots[i];
                workers[i] = new Thread(() =>
                {
                    try
                    {
                        while (GoOn() && queue.TryDequeue(out var item)) CopyOne(item.From, item.To, slot);
                    }
                    catch (Exception ex)
                    {
                        // a raw thread that throws takes the whole program down - stop the job instead
                        Fail(ex.Message);
                        Cancel();
                    }
                    finally
                    {
                        slot.Clear();
                    }
                })
                { IsBackground = true, Name = "Copy worker " + i };
                workers[i].Start();
            }
            foreach (var worker in workers) worker.Join();
        }
        else
        {
            foreach (var file in files)
            {
                if (!GoOn()) break;
                CopyOne(file.From, file.To, Slots[0]);
            }
            Slots[0].Clear();
        }

        if (Move) RemoveSources();
    }

    /// <summary>Where one source lands. A single item may have been given a new name.</summary>
    private string Destination(FsEntry source) =>
        Path.Combine(_target, _sources.Count == 1 && !string.IsNullOrEmpty(RenameTo)
            ? RenameTo!
            : source.DisplayName);

    /// <summary>
    /// The same-volume shortcut. False means it could not be done that way and the item has
    /// to go the long way round - which is what happens when a folder of that name is
    /// already at the destination and the two have to be merged.
    /// </summary>
    private bool Rename(FsEntry source, string destination)
    {
        // docs -> Docs: the "destination" is the item itself, so no question and no merge
        if (SamePath(source.FullPath, destination))
        {
            if (!MoveFileEx(Long(source.FullPath), Long(destination), 0)) return false;
            Interlocked.Increment(ref _renamed);
            return true;
        }

        if (Exists(destination))
        {
            if (source.IsDir) return false;   // merging two trees is the copy path's job

            var answer = Answer(destination);
            if (answer == Conflict.Cancel) { Cancel(); return true; }
            if (answer == Conflict.Skip) { Interlocked.Increment(ref _skipped); return true; }
            ClearBlocking(destination);
            _settled[destination] = answer;   // the copy path must not ask again if the rename fails
        }

        if (!MoveFileEx(Long(source.FullPath), Long(destination), MOVEFILE_REPLACE_EXISTING))
            return false;   // whatever the reason, the copy path gets its turn

        _settled.TryRemove(destination, out _);
        Interlocked.Increment(ref _renamed);
        return true;
    }

    /// <summary>
    /// After a cross-volume move: away with the sources that are safely at the other end,
    /// then the folders they sat in, deepest first. A folder that still holds something - a
    /// file that was skipped, or one that failed - is left alone on purpose.
    /// </summary>
    private void RemoveSources()
    {
        foreach (var file in _moved)
        {
            GoOn();   // only waits out a pause: after a Cancel what was moved still has to leave the source
            ClearReadOnly(file);
            if (!DeleteFile(Long(file))) Fail(file + ": " + Marshal.GetLastWin32Error().AsMessage());
        }

        _emptied.Sort((a, b) => b.Length.CompareTo(a.Length));
        foreach (var folder in _emptied)
        {
            // its copy was never created on the other side - an empty folder removed here
            // would exist nowhere any more
            if (_emptiedTo.TryGetValue(folder, out var twin) && _notMade.Contains(twin)) continue;
            if (RemoveDirectory(Long(folder))) continue;
            var error = Marshal.GetLastWin32Error();
            // not empty means something was skipped or failed - that is not an error here
            if (error != ERROR_DIR_NOT_EMPTY && error != ERROR_FILE_NOT_FOUND)
                Fail(folder + ": " + error.AsMessage());
        }
    }

    /// <summary>Walks a source folder and lists everything that has to be created or copied.</summary>
    private void Collect(string from, string to, List<string> folders, List<(string, string, long)> files)
    {
        if (!GoOn()) return;
        folders.Add(to);
        if (Move) { _emptied.Add(from); _emptiedTo[from] = to; }
        DirectoryInfo[] subdirs;
        FileInfo[] entries;
        try
        {
            // a tree deeper than 260 characters only opens with the \\?\ prefix
            var dir = new DirectoryInfo(Long(from));
            subdirs = dir.GetDirectories();
            entries = dir.GetFiles();
        }
        catch (Exception ex)
        {
            Fail($"{from}: {ex.Message}");
            return;
        }

        // built from the plain path, not FullName - that would carry the prefix into messages
        foreach (var file in entries) files.Add((Path.Combine(from, file.Name), Path.Combine(to, file.Name), file.Length));
        _found = files.Count;

        foreach (var sub in subdirs)
        {
            // a junction or a symlink is not followed - copying through one can loop for ever;
            // said, though, or a move would report success and leave it behind unnoticed
            if (LongPath.IsLink(Path.Combine(from, sub.Name), sub.Attributes))
            {
                Fail($"{Path.Combine(from, sub.Name)}: a link to another folder - left out");
                continue;
            }
            Collect(Path.Combine(from, sub.Name), Path.Combine(to, sub.Name), folders, files);
        }
    }

    private void CopyOne(string from, string to, CopySlot slot)
    {
        slot.Start(from, SizeOf(from));

        // With the connection gone the destination looks absent and the overwrite question
        // would be skipped - so a network error here means waiting first, then asking again.
        var attributes = GetFileAttributes(Long(to));
        if (attributes == INVALID_FILE_ATTRIBUTES && IsNetworkError(Marshal.GetLastWin32Error()))
        {
            if (!WaitForNetwork(from, to, slot)) return;
            slot.Start(from, SizeOf(from));   // the size could not be read while it was down
            attributes = GetFileAttributes(Long(to));
        }

        if (attributes != INVALID_FILE_ATTRIBUTES)
        {
            // the same-volume rename may have asked already and then failed to replace - that answer holds
            var answer = _settled.TryRemove(to, out var kept) ? kept : Answer(to);
            if (answer == Conflict.Cancel) { Cancel(); return; }
            if (answer == Conflict.Skip)
            {
                Interlocked.Add(ref _passedBytes, slot.Size);
                Interlocked.Increment(ref _skipped);
                Interlocked.Increment(ref _doneFiles);
                return;
            }
            ClearBlocking(to);
        }

        var flags = slot.Size >= NoBufferingFrom ? COPY_FILE_NO_BUFFERING : 0u;
        long reported = 0;

        // the callback runs on this thread - it only counts, never touches a control
        uint Progress(long total, long transferred, long a, long b, uint c, uint d, IntPtr e, IntPtr f, IntPtr g)
        {
            Interlocked.Add(ref _doneBytes, transferred - reported);
            reported = transferred;
            slot.Done = transferred;
            return GoOn() ? PROGRESS_CONTINUE : PROGRESS_CANCEL;   // a pause is waited out right here
        }

        for (var attempt = 1; ; attempt++)
        {
            if (CopyFileEx(Long(from), Long(to), Progress, IntPtr.Zero, ref _cancel, flags))
            {
                // only a file that is provably at the other end may be deleted afterwards
                if (Move) _moved.Add(from);
                Interlocked.Increment(ref _copied);
                break;
            }

            var error = Marshal.GetLastWin32Error();
            if (Cancelled) return;   // stopped halfway - Windows took the half copy away, so it is not done

            // The share went away under the copy - sleep, Wi-Fi dropping out. Wait for it
            // and copy the file again from the start; what went across so far is uncounted.
            if (IsNetworkError(error) && attempt < MaxNetworkRetries)
            {
                if (!WaitForNetwork(from, to, slot)) return;
                Interlocked.Add(ref _doneBytes, -reported);
                reported = 0;
                slot.Done = 0;
                ClearBlocking(to);   // a half copy may already carry the source's read-only bit
                continue;
            }

            Interlocked.Add(ref _passedBytes, Math.Max(0, slot.Size - reported));
            Fail(Path.GetFileName(from) + ": " + error.AsMessage());
            break;
        }

        Interlocked.Increment(ref _doneFiles);
    }

    // ---- a connection that goes away --------------------------------------------------

    /// <summary>How long a lost share is waited for - Wi-Fi after a wake-up takes a while.</summary>
    private static readonly TimeSpan NetworkWait = TimeSpan.FromMinutes(3);

    /// <summary>A share that keeps dropping out gets this many tries per file, then the error stands.</summary>
    private const int MaxNetworkRetries = 5;

    /// <summary>The errors a share that has gone away gives - not those of a file that is wrong.</summary>
    private static bool IsNetworkError(int error) => error is
        6      // ERROR_INVALID_HANDLE - the open handle did not survive the sleep
        or 51  // ERROR_REM_NOT_LIST
        or 53  // ERROR_BAD_NETPATH
        or 55  // ERROR_DEV_NOT_EXIST
        or 59  // ERROR_UNEXP_NET_ERR
        or 64  // ERROR_NETNAME_DELETED
        or 67  // ERROR_BAD_NET_NAME
        or 121 // ERROR_SEM_TIMEOUT
        or 1222 // ERROR_NO_NETWORK
        or 1231 // ERROR_NETWORK_UNREACHABLE
        or 1232 // ERROR_HOST_UNREACHABLE
        or 1236 // ERROR_CONNECTION_ABORTED
        or 2250; // ERROR_NOT_CONNECTED

    /// <summary>
    /// Waits until the folders on both sides answer again. True to go on; false when the
    /// job was stopped or the network did not come back - then the whole job stops with one
    /// message, rather than every file left failing on its own.
    /// </summary>
    private bool WaitForNetwork(string from, string to, CopySlot slot)
    {
        var fromDir = Path.GetDirectoryName(from) ?? from;
        var toDir = Path.GetDirectoryName(to) ?? to;
        var deadline = DateTime.UtcNow + NetworkWait;
        slot.Waiting = "connection lost - waiting for it to come back...";
        try
        {
            while (!Cancelled && DateTime.UtcNow < deadline)
            {
                if (Paused)
                {
                    // paused with the network away: the time to come back starts at Resume
                    if (!GoOn()) break;
                    deadline = DateTime.UtcNow + NetworkWait;
                }
                if (Exists(fromDir) && Exists(toDir)) return true;
                // in short steps, so Cancel is heard
                for (var i = 0; i < 8 && !Cancelled; i++) Thread.Sleep(250);
            }
        }
        finally
        {
            slot.Waiting = null;
        }

        if (Cancelled) return false;
        lock (_askLock)
        {
            // several workers can time out together - one message is enough
            if (!_networkGaveUp)
            {
                _networkGaveUp = true;
                Fail($"The connection did not come back within {NetworkWait.TotalMinutes:0} minutes - stopped at {Path.GetFileName(from)}");
            }
        }
        Cancel();
        return false;
    }

    private bool _networkGaveUp;

    /// <summary>
    /// The overwrite question, asked once even when several threads hit it at the same
    /// moment - the first answer with "for all the rest" ticked settles it for the others.
    /// </summary>
    private Conflict Answer(string target)
    {
        if (_standing != Conflict.Ask) return _standing;

        lock (_askLock)
        {
            // another worker may have settled it while this one waited for the lock
            return _standing != Conflict.Ask ? _standing : (AskConflict?.Invoke(target) ?? Conflict.Skip);
        }
    }

    private void Fail(string message)
    {
        Interlocked.Increment(ref _problems);
        lock (Errors)
        {
            if (Errors.Count < 50) Errors.Add(message);   // a broken share must not fill memory
        }
    }

    /// <summary>Keeps a later answer for every remaining file of this job.</summary>
    public void RememberChoice(Conflict choice) => _standing = choice;

    // ---- Alt+F5, packing ------------------------------------------------------------

    /// <summary>
    /// Writes everything into a ZIP next to the final name and swaps it in only at the
    /// end. A cancelled or failed run then leaves no half archive behind - and an archive
    /// that was being replaced is still the old one.
    /// </summary>
    private void RunPack(string archive)
    {
        // Names inside the archive are relative: a marked folder keeps its own name as
        // the top level, the way Total Commander and Explorer pack it
        var files = new List<(string From, string To, long Size)>();
        var folders = new List<string>();
        foreach (var source in _sources)
        {
            if (!GoOn()) return;
            if (source.IsDir) Collect(source.FullPath, source.DisplayName, folders, files);
            else files.Add((source.FullPath, source.DisplayName, SizeOf(source.FullPath)));
        }
        // An archive named like one of the items would replace that item with an archive
        // of everything else - the caller refuses it; this is the last line of defence.
        if (_sources.Any(s => SamePath(s.FullPath, archive)))
        {
            Fail($"{Path.GetFileName(archive)}: it is one of the items being packed");
            Cancel();
            return;
        }

        // packing a folder into itself must not swallow its own archive
        // nor the half-written archive, or one left behind by a run that was killed
        files.RemoveAll(f => SamePath(f.From, archive) || SamePath(f.From, archive + ".part"));

        TotalFiles = files.Count;
        TotalBytes = files.Sum(f => f.Size);

        if (Exists(archive))
        {
            // skip means nothing to do here - the archive is the only "file" of this job
            var answer = Answer(archive);
            if (answer != Conflict.Overwrite) { Cancel(); return; }
        }

        var part = archive + ".part";
        var slot = Slots[0];
        try
        {
            using (var stream = new FileStream(Long(part), FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                // every folder gets its entry, so an empty one comes back out too
                folders.Sort(StringComparer.OrdinalIgnoreCase);
                foreach (var folder in folders) zip.CreateEntry(EntryName(folder) + "/");

                var buffer = new byte[1 << 20];
                foreach (var file in files)
                {
                    if (!GoOn()) break;
                    PackOne(zip, file.From, file.To, file.Size, buffer, slot);
                }
                slot.Clear();
            }
        }
        catch (Exception ex)
        {
            // the disk filled up, the share went away - nothing usable was written
            Fail(Path.GetFileName(archive) + ": " + ex.Message);
            Cancel();
        }

        if (Cancelled)
        {
            DeleteFile(Long(part));
            return;
        }

        ClearBlocking(archive);
        if (!MoveFileEx(Long(part), Long(archive), MOVEFILE_REPLACE_EXISTING))
        {
            Fail(Path.GetFileName(archive) + ": " + Marshal.GetLastWin32Error().AsMessage());
            DeleteFile(Long(part));
        }
    }

    /// <summary>One file into the archive, a megabyte at a time so it counts and can stop.</summary>
    private void PackOne(ZipArchive zip, string from, string name, long size, byte[] buffer, CopySlot slot)
    {
        slot.Start(from, size);
        long done = 0;
        try
        {
            // opened before the entry exists: a locked file must not leave an empty entry
            using var input = new FileStream(Long(from), FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan);

            var entry = zip.CreateEntry(EntryName(name), AlreadyPacked(name) ? CompressionLevel.NoCompression : CompressionLevel.Optimal);
            entry.LastWriteTime = ZipTime(File.GetLastWriteTime(Long(from)));

            // A source that cannot be read is this file's problem; an archive that cannot be
            // written is the whole job's. Taken for a per-file error, a hiccup of the target
            // share left a broken archive that was then renamed over the good old one.
            Stream output;
            try { output = entry.Open(); }
            catch (IOException ex) { throw new ArchiveWriteException(ex); }
            try
            {
                int read;
                while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    if (!GoOn()) return;
                    try { output.Write(buffer, 0, read); }
                    catch (IOException ex) { throw new ArchiveWriteException(ex); }
                    done += read;
                    Interlocked.Add(ref _doneBytes, read);
                    slot.Done = done;
                }
            }
            finally
            {
                try { output.Dispose(); }
                catch (IOException ex) { throw new ArchiveWriteException(ex); }
            }
            Interlocked.Increment(ref _copied);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Interlocked.Add(ref _passedBytes, Math.Max(0, size - done));
            Fail(Path.GetFileName(from) + ": " + ex.Message
                 + (done > 0 ? " - only its first part is in the archive" : string.Empty));
        }
        finally
        {
            Interlocked.Increment(ref _doneFiles);
        }
    }

    /// <summary>ZIP wants forward slashes; Windows paths have the other kind.</summary>
    private static string EntryName(string relative) => relative.Replace('\\', '/');

    /// <summary>
    /// Formats that are compressed already. Deflate would only burn time on them and win
    /// nothing, so they go in as they are - what 7-Zip and Total Commander do too.
    /// </summary>
    private static readonly HashSet<string> Packed = new(StringComparer.OrdinalIgnoreCase)
    {
        ".zip", ".7z", ".rar", ".gz", ".tgz", ".bz2", ".xz", ".zst", ".cab",
        ".jpg", ".jpeg", ".png", ".gif", ".webp", ".heic",
        ".mp3", ".m4a", ".aac", ".ogg", ".opus", ".flac",
        ".mp4", ".m4v", ".mkv", ".avi", ".mov", ".webm", ".wmv",
        ".docx", ".xlsx", ".pptx", ".odt", ".ods", ".jar", ".apk", ".nupkg"
    };

    private static bool AlreadyPacked(string name) => Packed.Contains(Path.GetExtension(name));

    /// <summary>A ZIP stores DOS time, 1980 to 2107 - anything outside would throw.</summary>
    private static DateTimeOffset ZipTime(DateTime when)
    {
        if (when.Year < 1980) return new DateTimeOffset(new DateTime(1980, 1, 1, 0, 0, 0));
        if (when.Year > 2107) return new DateTimeOffset(new DateTime(2107, 12, 31, 0, 0, 0));
        return new DateTimeOffset(when);
    }

    // ---- helpers --------------------------------------------------------------------

    /// <summary>Files this big are copied past the cache - a huge file would flush everything else out of it.</summary>
    private const long NoBufferingFrom = 64L * 1024 * 1024;

    /// <summary>How many files a parallel copy has in flight - see the constructor.</summary>
    private const int ParallelWorkers = 8;

    private static long SizeOf(string path)
    {
        try { return new FileInfo(Long(path)).Length; }
        catch { return 0; }
    }

    private static bool Exists(string path)
    {
        var attributes = GetFileAttributes(Long(path));
        return attributes != INVALID_FILE_ATTRIBUTES;
    }

    /// <summary>
    /// Read-only, hidden and system on a file about to be replaced: CopyFileEx refuses to
    /// overwrite any of them with "access denied" - desktop.ini and Thumbs.db in a merge.
    /// The copy brings the source's own attributes along anyway.
    /// </summary>
    private static void ClearBlocking(string path)
    {
        const uint blocking = FILE_ATTRIBUTE_READONLY | FILE_ATTRIBUTE_HIDDEN | FILE_ATTRIBUTE_SYSTEM;
        var attributes = GetFileAttributes(Long(path));
        if (attributes != INVALID_FILE_ATTRIBUTES && (attributes & blocking) != 0)
            SetFileAttributes(Long(path), attributes & ~blocking);
    }

    private static void ClearReadOnly(string path)
    {
        var attributes = GetFileAttributes(Long(path));
        if (attributes != INVALID_FILE_ATTRIBUTES && (attributes & FILE_ATTRIBUTE_READONLY) != 0)
            SetFileAttributes(Long(path), attributes & ~FILE_ATTRIBUTE_READONLY);
    }

    private static bool IsLink(string path)
    {
        var attributes = GetFileAttributes(Long(path));
        return attributes != INVALID_FILE_ATTRIBUTES && (attributes & FILE_ATTRIBUTE_REPARSE_POINT) != 0;
    }

    /// <summary>The same path, maybe in another case - Windows names are case-blind.</summary>
    internal static bool SamePath(string a, string b) =>
        string.Equals(LongPath.Strip(a).TrimEnd('\\'), LongPath.Strip(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    private void MakeDirectory(string path)
    {
        if (CreateDirectory(Long(path), IntPtr.Zero)) return;
        var error = Marshal.GetLastWin32Error();
        if (error == ERROR_ALREADY_EXISTS) return;

        // The share dropped while the tree went up: wait for it and try once more. Left
        // missing, the folder made every file meant for it wait three minutes for a
        // place that could never come back, and then stopped the whole job.
        if (IsNetworkError(error) && WaitForNetwork(path, path, Slots[0]))
        {
            if (CreateDirectory(Long(path), IntPtr.Zero)) return;
            error = Marshal.GetLastWin32Error();
            if (error == ERROR_ALREADY_EXISTS) return;
        }
        _notMade.Add(path);
        Fail($"{path}: {error.AsMessage()}");
    }

    /// <summary>The archive itself could not be written - ends the packing, unlike a source that cannot be read.</summary>
    private sealed class ArchiveWriteException : Exception
    {
        public ArchiveWriteException(Exception inner) : base(inner.Message, inner) { }
    }

    /// <summary>The \\?\ form the native calls need past 260 characters - see <see cref="LongPath"/>.</summary>
    internal static string Long(string path) => LongPath.Prefix(path);

    // ---- native ---------------------------------------------------------------------

    private const uint ES_CONTINUOUS = 0x80000000;
    private const uint ES_SYSTEM_REQUIRED = 0x00000001;

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);

    private const uint PROGRESS_CONTINUE = 0;
    private const uint PROGRESS_CANCEL = 1;
    private const uint COPY_FILE_NO_BUFFERING = 0x00001000;
    private const uint INVALID_FILE_ATTRIBUTES = 0xFFFFFFFF;
    private const uint FILE_ATTRIBUTE_READONLY = 0x00000001;
    private const uint FILE_ATTRIBUTE_HIDDEN = 0x00000002;
    private const uint FILE_ATTRIBUTE_SYSTEM = 0x00000004;
    private const uint FILE_ATTRIBUTE_REPARSE_POINT = 0x00000400;
    private const int ERROR_ALREADY_EXISTS = 183;
    private const int ERROR_DIR_NOT_EMPTY = 145;
    private const int ERROR_FILE_NOT_FOUND = 2;
    private const uint MOVEFILE_REPLACE_EXISTING = 0x00000001;

    private delegate uint CopyProgressRoutine(long totalSize, long transferred,
        long chunkSize, long chunkTransferred, uint stream, uint reason,
        IntPtr source, IntPtr destination, IntPtr data);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CopyFileEx(string from, string to,
        CopyProgressRoutine? routine, IntPtr data, ref int cancel, uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateDirectory(string path, IntPtr security);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFileAttributes(string path);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileAttributes(string path, uint attributes);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MoveFileEx(string from, string to, uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteFile(string path);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RemoveDirectory(string path);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumePathName(string path, StringBuilder volume, int length);

    /// <summary>
    /// True when both paths sit on the same volume, so a move is a rename. Windows is asked
    /// rather than the drive letters compared - a folder can have another volume mounted
    /// into it, and then the letters match while the volumes do not.
    /// </summary>
    private static bool SameVolume(string a, string b)
    {
        var left = new StringBuilder(300);
        var right = new StringBuilder(300);
        if (!GetVolumePathName(Long(a), left, left.Capacity) || !GetVolumePathName(Long(b), right, right.Capacity))
            return false;
        // a prefixed path answers with a prefixed volume - compare them the same way
        return string.Equals(LongPath.Strip(left.ToString()), LongPath.Strip(right.ToString()), StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// One copying thread as the progress window sees it. Written by the worker, read by the
/// UI timer, so the byte count goes through Interlocked - a torn long would show nonsense.
/// </summary>
internal sealed class CopySlot
{
    private long _done;

    public string File { get; private set; } = string.Empty;
    public long Size { get; private set; }

    /// <summary>Set while the thread waits for a lost connection - the window says so instead of the bytes.</summary>
    public volatile string? Waiting;

    public long Done
    {
        get => Interlocked.Read(ref _done);
        set => Interlocked.Exchange(ref _done, value);
    }

    public void Start(string file, long size)
    {
        File = file;
        Size = size;
        Done = 0;
    }

    public void Clear()
    {
        File = string.Empty;
        Size = 0;
        Done = 0;
        Waiting = null;
    }
}

internal static class Win32Text
{
    /// <summary>The message Windows itself would show for an error code.</summary>
    public static string AsMessage(this int error) =>
        new System.ComponentModel.Win32Exception(error).Message.TrimEnd('.');
}
