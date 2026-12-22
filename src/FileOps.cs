using System.Runtime.InteropServices;

namespace MHCommander;

/// <summary>
/// File operations done through the shell, so they behave exactly like Explorer:
/// the recycle bin works, the progress dialog is the familiar one and a delete of a
/// locked file gives the usual message.
/// </summary>
internal static class FileOps
{
    private const uint FO_DELETE = 0x0003;
    private const ushort FOF_SILENT = 0x0004;
    private const ushort FOF_NOCONFIRMATION = 0x0010;
    private const ushort FOF_ALLOWUNDO = 0x0040;          // this is what sends it to the recycle bin
    private const ushort FOF_NOCONFIRMMKDIR = 0x0200;
    private const ushort FOF_NOERRORUI = 0x0400;
    private const ushort FOF_WANTNUKEWARNING = 0x4000;

    /// <summary>
    /// One item, no window of any kind - for <see cref="DeleteJob"/> on its own thread.
    /// The shell reports a locked or missing file through the return code instead of a
    /// dialog; 0 is success.
    /// </summary>
    public static int DeleteSilently(string path, bool permanent)
    {
        var flags = (ushort)(FOF_NOCONFIRMATION | FOF_NOCONFIRMMKDIR | FOF_SILENT | FOF_NOERRORUI);
        // without the nuke warning the shell deletes for good, and says nothing, whatever
        // the bin cannot take - too big for it, too long a path, a bin switched off
        if (!permanent) flags |= FOF_ALLOWUNDO | FOF_WANTNUKEWARNING;
        var code = Shell(IntPtr.Zero, path + "\0", flags, null, out var aborted);
        return code == 0 && aborted ? -1 : code;
    }

    /// <summary>
    /// Whether a delete here can go to the recycle bin. Only local fixed disks have one:
    /// on a share or a mapped network drive, and on a stick or a card, Windows deletes
    /// for good even when the recycle bin was asked for.
    /// </summary>
    public static bool HasRecycleBin(string path) => NoRecycleBinReason(path) == null;

    /// <summary>A share or a mapped network drive - where a delete gains from going in parallel.</summary>
    public static bool IsNetwork(string path)
    {
        if (NetPath.IsUnc(path)) return true;
        try
        {
            var root = Path.GetPathRoot(path);
            return !string.IsNullOrEmpty(root) && new DriveInfo(root).DriveType == DriveType.Network;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>"a network drive", "a removable drive" - or null when there is a recycle bin.</summary>
    public static string? NoRecycleBinReason(string path)
    {
        if (NetPath.IsUnc(path)) return "a network drive";
        try
        {
            var root = Path.GetPathRoot(path);
            if (string.IsNullOrEmpty(root)) return null;
            return new DriveInfo(root).DriveType switch
            {
                DriveType.Network => "a network drive",
                DriveType.Removable => "a removable drive",
                DriveType.CDRom => "a CD / DVD",
                DriveType.Ram => "a RAM disk",
                _ => null
            };
        }
        catch
        {
            return null;
        }
    }

    /// <summary>What a SHFileOperation code means. The old DE_* codes above 0x70 have no Win32 text.</summary>
    public static string Describe(int code) => code switch
    {
        -1 => "stopped by the shell",
        0x71 => "source and target are the same file",
        0x74 => "the name is too long",
        0x78 => "access denied",
        0x7C => "the path is not valid",
        0x402 => "the path is not valid",
        < 0x70 => code.AsMessage(),
        _ => $"shell error 0x{code:X}"
    };

    // wide API - CharSet.Unicode or the paths marshal as ANSI and the shell fails oddly
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        public int fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT lpFileOp);

    // In a 32-bit process the native struct is packed to one byte: fAnyOperationsAborted
    // sits at offset 18, not 20. With the natural layout a delete cancelled in the shell's
    // dialog read as done.
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 1)]
    private struct SHFILEOPSTRUCT32
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        public int fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")]
    private static extern int SHFileOperation32(ref SHFILEOPSTRUCT32 lpFileOp);

    /// <summary>FO_DELETE through the struct that fits this process.</summary>
    private static int Shell(IntPtr owner, string from, ushort flags, string? title, out bool aborted)
    {
        int code;
        if (IntPtr.Size == 4)
        {
            var op = new SHFILEOPSTRUCT32 { hwnd = owner, wFunc = FO_DELETE, pFrom = from, fFlags = flags, lpszProgressTitle = title };
            code = SHFileOperation32(ref op);
            aborted = op.fAnyOperationsAborted != 0;
        }
        else
        {
            var op = new SHFILEOPSTRUCT { hwnd = owner, wFunc = FO_DELETE, pFrom = from, fFlags = flags, lpszProgressTitle = title };
            code = SHFileOperation(ref op);
            aborted = op.fAnyOperationsAborted != 0;
        }
        return code;
    }

    public enum DeleteResult { Done, Aborted, Failed }

    /// <summary>
    /// Deletes the given paths. Runs on the UI thread on purpose - the shell wants an
    /// owner window and pumps its own messages while its progress dialog is up.
    /// </summary>
    public static DeleteResult Delete(IntPtr owner, IReadOnlyList<string> paths, bool permanent, out string? error)
    {
        error = null;
        if (paths.Count == 0) return DeleteResult.Done;

        // the shell expects a double null terminated list; the marshaller adds the last one
        var list = string.Join("\0", paths) + "\0";

        var flags = (ushort)(FOF_NOCONFIRMATION | FOF_NOCONFIRMMKDIR);
        // the shell asks before it deletes for good what the bin cannot take
        if (!permanent) flags |= FOF_ALLOWUNDO | FOF_WANTNUKEWARNING;

        var code = Shell(owner, list, flags, "MHCommander", out var aborted);
        if (aborted) return DeleteResult.Aborted;
        if (code == 0) return DeleteResult.Done;

        error = Describe(code);
        return DeleteResult.Failed;
    }
}

/// <summary>
/// A delete sent to the background (F2 in the delete question), on its own STA thread -
/// the shell wants COM. It has to look busy the whole time, even over 100 000 files on a
/// share, so it goes in two steps the status line can show:
///
/// 1. <b>Counting</b> - every file under the items, counted as it goes (<see cref="FoundFiles"/>);
///    the bar animates, since there is no total yet.
/// 2. <b>Deleting</b> - where there is no recycle bin (Shift+Del, a network drive, a stick)
///    the files are deleted here, so the bar moves by the file and Cancel stops at once -
///    on a network drive eight at a time (<see cref="Parallel"/>), from the listing the
///    count already made, so the share is read only once. What goes to the recycle bin goes through the shell item by item
///    (<see cref="FileOps.DeleteSilently"/>) - moving to the bin is the shell's job - and
///    while one item is with the shell the bar animates (<see cref="InShell"/>).
///
/// Links inside a folder (junctions, symbolic links) are removed as links; what they
/// point to is never gone into. What fails is collected and said at the end.
/// Counters are written on the worker and read by the status line on a timer.
/// </summary>
internal sealed class DeleteJob
{
    private const int MaxErrors = 200;

    private readonly IReadOnlyList<string> _paths;
    private readonly List<string> _errors = new();
    private long _foundFiles;
    private long _totalFiles;
    private long _doneFiles;
    private int _doneItems;
    private int _errorCount;
    private int _cancel;
    private int _counting = 1;
    private int _inShell;

    public DeleteJob(IReadOnlyList<string> paths, bool permanent, string folder)
    {
        _paths = paths;
        Permanent = permanent;
        Folder = folder;
        ToRecycleBin = !permanent && FileOps.HasRecycleBin(folder);
        Parallel = !ToRecycleBin && FileOps.IsNetwork(folder);
    }

    public bool Permanent { get; }

    /// <summary>What is deleted, as the question put it - "okz jana" or "3 items".</summary>
    public string What { get; init; } = string.Empty;

    /// <summary>False also without Shift+Del when the folder has no recycle bin - a share, a stick.</summary>
    public bool ToRecycleBin { get; }

    /// <summary>The folder the items are deleted from - its panel refreshes while this runs.</summary>
    public string Folder { get; }

    public int TotalItems => _paths.Count;
    public int DoneItems => Volatile.Read(ref _doneItems);

    /// <summary>Still counting - there is no total yet, only <see cref="FoundFiles"/>.</summary>
    public bool Counting => Volatile.Read(ref _counting) != 0;
    public long FoundFiles => Interlocked.Read(ref _foundFiles);

    /// <summary>One item is with the shell right now (the recycle bin) - no finer progress than that.</summary>
    public bool InShell => Volatile.Read(ref _inShell) != 0;

    public long TotalFiles => Interlocked.Read(ref _totalFiles);
    public long DoneFiles => Interlocked.Read(ref _doneFiles);
    public bool Cancelled => Volatile.Read(ref _cancel) != 0;

    /// <summary>Read once the job is over - the worker is the only writer until then.</summary>
    public IReadOnlyList<string> Errors => _errors;
    public int ErrorCount => Volatile.Read(ref _errorCount);

    /// <summary>Stops at the next file - or, for the recycle bin, before the next item.</summary>
    public void Cancel() => Interlocked.Exchange(ref _cancel, 1);

    public void Start(Action finished)
    {
        var thread = new Thread(() =>
        {
            try { Run(); }
            catch (Exception ex) { Fail("-", ex.Message); }
            finally { finished(); }
        })
        { IsBackground = true, Name = "MHCommander delete" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    /// <summary>
    /// Files deleted at once on a network drive. A delete over SMB waits on round trips,
    /// not on the wire, and the server takes many requests at a time - so eight workers
    /// hide the waiting. A local disk gains nothing (an HDD would only seek more), so
    /// there it stays one at a time.
    /// </summary>
    private const int Workers = 8;

    /// <summary>Several files at once - on a network drive only, see <see cref="Workers"/>.</summary>
    public bool Parallel { get; }

    /// <summary>What one item turned out to hold, gathered once while counting and used for the delete.</summary>
    private sealed class Plan
    {
        /// <summary>Files, and links to files - each one File.Delete.</summary>
        public readonly List<Entry> Files = new();

        /// <summary>
        /// Folders in the order they were found (a parent before its children), links to
        /// folders among them. Walked backwards, every folder comes after what it holds.
        /// </summary>
        public readonly List<Entry> Folders = new();

        /// <summary>Files plus folder links - what the bar counts.</summary>
        public long Weight;
    }

    private readonly struct Entry
    {
        public Entry(string path, FileAttributes attributes)
        {
            Path = path;
            Attributes = attributes;
        }

        public string Path { get; }
        public FileAttributes Attributes { get; }
        public bool IsLink => LongPath.IsLink(Path, Attributes);
    }

    private void Run()
    {
        // 1. count - live, so a share with 100 000 files shows it is doing something. The
        //    listing is kept: the delete works from it and never reads the share twice.
        var plans = new Plan[_paths.Count];
        for (var i = 0; i < _paths.Count && !Cancelled; i++)
        {
            plans[i] = Collect(_paths[i], keep: !ToRecycleBin);
            Interlocked.Add(ref _totalFiles, plans[i].Weight);
        }
        Interlocked.Exchange(ref _counting, 0);

        // 2. delete
        for (var i = 0; i < _paths.Count && !Cancelled; i++)
        {
            var before = DoneFiles;
            if (ToRecycleBin)
            {
                Interlocked.Exchange(ref _inShell, 1);
                var code = FileOps.DeleteSilently(_paths[i], false);
                Interlocked.Exchange(ref _inShell, 0);
                if (code != 0) Fail(_paths[i], FileOps.Describe(code));
            }
            else
            {
                Delete(plans[i]);
            }
            // whatever the item did count by itself, it now weighs exactly what it was counted at
            if (!Cancelled) Interlocked.Exchange(ref _doneFiles, before + plans[i].Weight);
            Interlocked.Increment(ref _doneItems);
        }
    }

    /// <summary>
    /// Lists everything under a path, links not followed, every file bumping
    /// <see cref="FoundFiles"/>. With <paramref name="keep"/> off (the recycle bin, where
    /// the shell does the work) only the count is kept.
    /// </summary>
    private Plan Collect(string path, bool keep)
    {
        var plan = new Plan();
        var p = Prefixed(path);
        FileAttributes attributes;
        try
        {
            attributes = File.GetAttributes(p);
        }
        catch
        {
            // not there or not readable - one entry, and the delete will say why
            if (keep) plan.Files.Add(new Entry(p, 0));
            plan.Weight = 1;
            return plan;
        }

        var isDir = (attributes & FileAttributes.Directory) != 0;
        if (!isDir || LongPath.IsLink(p, attributes))
        {
            if (keep) (isDir ? plan.Folders : plan.Files).Add(new Entry(p, attributes));
            Interlocked.Increment(ref _foundFiles);
            plan.Weight = 1;
            return plan;
        }

        if (keep) plan.Folders.Add(new Entry(p, attributes));
        var pending = new Stack<string>();
        pending.Push(p);
        while (pending.Count > 0 && !Cancelled)
        {
            var dir = pending.Pop();
            try
            {
                foreach (var info in new DirectoryInfo(dir).EnumerateFileSystemInfos())
                {
                    var a = info.Attributes;
                    var entry = new Entry(info.FullName, a);
                    if ((a & FileAttributes.Directory) != 0)
                    {
                        if (keep) plan.Folders.Add(entry);
                        if (entry.IsLink)
                        {
                            plan.Weight++;                          // a folder link is removed, never entered
                            Interlocked.Increment(ref _foundFiles);
                        }
                        else
                        {
                            pending.Push(info.FullName);
                        }
                    }
                    else
                    {
                        if (keep) plan.Files.Add(entry);
                        plan.Weight++;
                        Interlocked.Increment(ref _foundFiles);
                    }
                }
            }
            catch
            {
                // a folder that cannot be listed keeps what it gave; removing it will say why
            }
        }
        plan.Weight = Math.Max(1, plan.Weight);
        return plan;
    }

    /// <summary>Files first - in parallel on a share - then the folders, deepest first.</summary>
    private void Delete(Plan plan)
    {
        if (Parallel && plan.Files.Count > 1)
        {
            System.Threading.Tasks.Parallel.ForEach(plan.Files,
                new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = Workers },
                (entry, state) =>
                {
                    if (Cancelled) { state.Stop(); return; }
                    DeleteFile(entry);
                });
        }
        else
        {
            foreach (var entry in plan.Files)
            {
                if (Cancelled) return;
                DeleteFile(entry);
            }
        }

        for (var i = plan.Folders.Count - 1; i >= 0; i--)
        {
            if (Cancelled) return;
            var folder = plan.Folders[i];
            RemoveFolder(folder);
            if (folder.IsLink) Interlocked.Increment(ref _doneFiles);
        }
    }

    /// <summary>The attributes came with the listing - no extra round trip per file.</summary>
    private void DeleteFile(Entry entry)
    {
        try
        {
            if ((entry.Attributes & FileAttributes.ReadOnly) != 0)
                File.SetAttributes(entry.Path, entry.Attributes & ~FileAttributes.ReadOnly);
            File.Delete(entry.Path);
        }
        catch (Exception ex)
        {
            Fail(entry.Path, ex.Message);
        }
        Interlocked.Increment(ref _doneFiles);
    }

    /// <summary>Never recursive - the contents went file by file; a link goes as a link.</summary>
    private void RemoveFolder(Entry entry)
    {
        try
        {
            if ((entry.Attributes & FileAttributes.ReadOnly) != 0)
                File.SetAttributes(entry.Path, entry.Attributes & ~FileAttributes.ReadOnly);
            Directory.Delete(entry.Path, false);
        }
        catch (Exception ex)
        {
            Fail(entry.Path, ex.Message);
        }
    }

    /// <summary>
    /// The \\?\ spelling on every path, not only the long ones: the listing is built from
    /// the root, and a deep file under a short root would otherwise hit the 260 limit.
    /// </summary>
    private static string Prefixed(string path)
    {
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) return path;
        return NetPath.IsUnc(path) ? @"\\?\UNC\" + path.Substring(2) : @"\\?\" + path;
    }

    private void Fail(string path, string message)
    {
        Interlocked.Increment(ref _errorCount);
        // the long-path prefix is for the calls, not for the reader
        if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) path = @"\\" + path.Substring(8);
        else if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) path = path.Substring(4);
        var name = path.StartsWith(Folder, StringComparison.OrdinalIgnoreCase)
            ? path.Substring(Folder.Length).TrimStart('\\')
            : path;
        lock (_errors)   // the parallel workers report here too
        {
            if (_errors.Count < MaxErrors) _errors.Add($"{name}: {message.TrimEnd('.')}");
        }
    }
}

/// <summary>
/// The delete question. Enter deletes when it goes to the recycle bin and cancels when it
/// is for good; Esc always cancels. The background is a third way: F2 or the Background
/// button. Delete or F8 again confirms from the keyboard.
/// </summary>
internal sealed class DeleteDialog : ThemedForm
{
    public enum Choice { Cancel, Delete, Background }

    public Choice Result { get; private set; } = Choice.Cancel;

    private readonly Button _delete, _background;

    /// <param name="noRecycleBin">
    /// Why this place has no recycle bin ("a network drive") or null. Without Shift+Del
    /// the user expects the bin - the question has to say it will not be there.
    /// </param>
    /// <param name="quickParallel">
    /// A network drive: F2 deletes 8 files at once there (<see cref="DeleteJob.Parallel"/>),
    /// which is much faster than the shell's one by one - worth saying where the choice is made.
    /// </param>
    public DeleteDialog(string what, bool permanent, string? noRecycleBin = null, bool quickParallel = false)
    {
        var forGood = permanent || noRecycleBin != null;
        var extra = quickParallel ? 24 : 0;   // one more line, the buttons move down under it
        Text = forGood ? "Delete permanently" : "Delete";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = MaximizeBox = false;
        ShowIcon = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(480, 136 + extra);
        BackColor = Theme.Plane;
        Font = Theme.UiFont;

        var quick = new Label
        {
            Text = "Quick parallel delete: F2 deletes 8 files at once in the background.",
            ForeColor = Theme.Accent,
            AutoSize = true,
            Visible = quickParallel
        };
        quick.SetBounds(16, 70, 0, 0);

        var question = new Label
        {
            Text = forGood ? $"Delete {what} permanently?" : $"Delete {what} to the recycle bin?",
            ForeColor = Theme.Ink,
            Font = Theme.UiBold,
            AutoEllipsis = true
        };
        question.SetBounds(16, 18, 448, 22);

        var detail = new Label
        {
            Text = permanent
                ? "This cannot be undone - there is no recycle bin behind it."
                : noRecycleBin != null
                    ? $"There is no recycle bin on {noRecycleBin} - this deletes permanently."
                    : "It can be taken back from the recycle bin.",
            ForeColor = forGood ? Theme.Alarm : Theme.Muted,
            AutoSize = true
        };
        detail.SetBounds(16, 46, 0, 0);

        _background = new ThemeButton { Text = "F2 Background", KeyCap = true };
        _background.SetBounds(96, 90 + extra, 132, 28);
        _background.Click += (_, _) => Close(Choice.Background);
        _delete = new ThemeButton { Text = "Delete" };
        _delete.SetBounds(238, 90 + extra, 108, 28);
        _delete.Click += (_, _) => Close(Choice.Delete);
        var cancel = new ThemeButton { Text = "Cancel", DialogResult = DialogResult.Cancel };
        cancel.SetBounds(356, 90 + extra, 108, 28);

        Controls.AddRange(new Control[] { question, detail, quick, _background, _delete, cancel });
        // To the recycle bin, Enter deletes - it can be taken back from there, and a
        // commander is driven from the keyboard (asked for by the user). For good -
        // Shift+Del, a share, a stick - Enter stays Cancel: that one cannot be undone.
        // The focus has to start on the same button: a focused button takes Enter before
        // the AcceptButton does, and the first in the row is Background. (Found in testing.)
        var enter = forGood ? cancel : _delete;
        AcceptButton = enter;
        CancelButton = cancel;
        ActiveControl = enter;
        // The arrow keys walk the buttons in tab order, so the tab order has to be the
        // order on screen - left to right - or Left from Cancel wraps round to Background.
        _background.TabIndex = 0;
        _delete.TabIndex = 1;
        cancel.TabIndex = 2;
    }

    private void Close(Choice choice)
    {
        Result = choice;
        DialogResult = DialogResult.OK;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        // A Del held a moment too long keeps repeating into this dialog - an auto-repeat
        // (bit 30: the key was already down) must never confirm the delete it just asked about.
        var repeat = ((long)msg.LParam & 0x40000000) != 0;
        switch (keyData)
        {
            case Keys.F2: if (!repeat) _background.PerformClick(); return true;
            case Keys.Delete:
            case Keys.F8:
            case Keys.Shift | Keys.Delete:
            case Keys.Shift | Keys.F8:
                if (!repeat) _delete.PerformClick();
                return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}
