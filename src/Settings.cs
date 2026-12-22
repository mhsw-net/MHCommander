using System.Globalization;
using System.Text;

namespace MHCommander;

/// <summary>
/// What survives a restart. Kept as plain key=value lines in MHCommander.ini next to
/// the exe, so a copy on a stick carries its settings with it; when that folder cannot
/// be written (Program Files), the file goes to %APPDATA%\MHSW.NET instead. The file is
/// optional - without it every value below is the default the application always had.
///
/// No JSON on purpose: .NET Framework 4.8 has no serializer worth the name without a
/// package, and a dozen lines of text need none.
/// </summary>
internal static class Settings
{
    private const string FileName = "MHCommander.ini";
    private const int HistoryLength = 20;

    // ---- the values -------------------------------------------------------------------

    public static bool DarkMode { get; set; } = true;
    public static bool ShowHidden { get; set; }
    public static bool ParallelCopy { get; set; }

    public static Rectangle? WindowBounds { get; set; }
    public static bool WindowMaximized { get; set; }

    /// <summary>Left panel's share of the width, 0..1. Null until the user has dragged it.</summary>
    public static double? SplitterRatio { get; set; }

    public static string? LeftPath { get; set; }
    public static string? RightPath { get; set; }
    public static SortKey LeftSort { get; set; } = SortKey.Name;
    public static bool LeftAscending { get; set; } = true;
    public static SortKey RightSort { get; set; } = SortKey.Name;
    public static bool RightAscending { get; set; } = true;

    /// <summary>What F4 starts. Anything the shell can run, the file path is appended.</summary>
    public static string Editor { get; set; } = "notepad.exe";

    /// <summary>
    /// F4 per file type, the way Total Commander's internal associations do it: the first
    /// rule whose mask fits the name picks the program, <see cref="Editor"/> takes the rest.
    /// </summary>
    public static List<EditorRule> EditorRules { get; } = new();

    /// <summary>The first-run "add to Start menu" question was asked - it is never asked again.</summary>
    public static bool StartMenuOffered { get; set; }

    /// <summary>
    /// Ask mhsw.net at start whether a newer version exists (<see cref="UpdateCheck"/>).
    /// On by default; the F1 help says what the request carries and the right-click
    /// menu switches it off. CheckUpdates=0 in the ini does the same by hand.
    /// </summary>
    public static bool CheckUpdates { get; set; } = true;

    /// <summary>
    /// Test hook: where the update check goes instead of the live server, e.g. a local
    /// stub. Read from the ini (UpdateUrl=http://127.0.0.1:8765/update.php), kept when
    /// set, never created by the program itself.
    /// </summary>
    public static string? UpdateUrl { get; set; }

    /// <summary>The command line's Up/Down list, newest last.</summary>
    public static List<string> CommandHistory { get; } = new();

    /// <summary>Alt+Down - the folders each panel was in last, newest first.</summary>
    public static List<string> LeftRecent { get; } = new();
    public static List<string> RightRecent { get; } = new();

    /// <summary>Ctrl+D - the favourite folders, in the order the user put them.</summary>
    public static List<Favorite> Favorites { get; } = new();

    /// <summary>Where the file was read from or will be written; said in the status line once.</summary>
    public static string Location { get; private set; } = string.Empty;

    /// <summary>Set when the folder next to the exe refused the write and %APPDATA% took it.</summary>
    public static string? Note { get; private set; }

    // ---- files ------------------------------------------------------------------------

    private static string Portable =>
        Path.Combine(Path.GetDirectoryName(Application.ExecutablePath) ?? ".", FileName);

    private static string Roaming =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MHSW.NET", FileName);

    /// <summary>Reads whichever file exists, the portable one first. Missing is fine.</summary>
    public static void Load()
    {
        var path = File.Exists(Portable) ? Portable : File.Exists(Roaming) ? Roaming : Portable;
        // Both there: the portable one could not be written at some point (Program Files)
        // and the saves went to the profile. The newer file is the one in use - reading the
        // stale portable one threw away every change since, on every start.
        try
        {
            if (File.Exists(Portable) && File.Exists(Roaming) &&
                File.GetLastWriteTimeUtc(Roaming) > File.GetLastWriteTimeUtc(Portable)) path = Roaming;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* the portable one, then */ }
        Location = path;
        if (!File.Exists(path)) return;

        string[] lines;
        try
        {
            lines = File.ReadAllLines(path, Encoding.UTF8);
        }
        catch
        {
            return;   // an unreadable file is the same as none
        }

        var history = new SortedDictionary<int, string>();
        var favorites = new SortedDictionary<int, Favorite>();
        var editors = new SortedDictionary<int, EditorRule>();
        var leftRecent = new SortedDictionary<int, string>();
        var rightRecent = new SortedDictionary<int, string>();
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] == '#' || line[0] == ';') continue;
            var eq = line.IndexOf('=');
            if (eq <= 0) continue;
            var key = line.Substring(0, eq).Trim();
            var value = line.Substring(eq + 1).Trim();

            switch (key)
            {
                case "DarkMode": DarkMode = Bool(value, DarkMode); break;
                case "ShowHidden": ShowHidden = Bool(value, ShowHidden); break;
                case "ParallelCopy": ParallelCopy = Bool(value, ParallelCopy); break;
                case "WindowMaximized": WindowMaximized = Bool(value, WindowMaximized); break;
                case "WindowBounds": WindowBounds = Rect(value); break;
                case "SplitterRatio":
                    if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var ratio)
                        && ratio > 0.05 && ratio < 0.95)
                        SplitterRatio = ratio;
                    break;
                case "LeftPath": LeftPath = value.Length > 0 ? value : null; break;
                case "RightPath": RightPath = value.Length > 0 ? value : null; break;
                case "LeftSort": LeftSort = Sort(value, LeftSort); break;
                case "RightSort": RightSort = Sort(value, RightSort); break;
                case "LeftAscending": LeftAscending = Bool(value, LeftAscending); break;
                case "RightAscending": RightAscending = Bool(value, RightAscending); break;
                case "Editor": if (value.Length > 0) Editor = value; break;
                case "StartMenuOffered": StartMenuOffered = Bool(value, StartMenuOffered); break;
                case "CheckUpdates": CheckUpdates = Bool(value, CheckUpdates); break;
                case "UpdateUrl": UpdateUrl = value.Length > 0 ? value : null; break;
                default:
                    // LeftRecent0=C:\Work - the Alt+Down list, newest first
                    if (TryIndexed(key, "LeftRecent", out var lr)) { if (value.Length > 0) leftRecent[lr] = value; break; }
                    if (TryIndexed(key, "RightRecent", out var rr)) { if (value.Length > 0) rightRecent[rr] = value; break; }
                    // EditorRule0=*.txt *.htm|C:\...\uedit32.exe|%1 - neither a mask nor a
                    // path can hold '|'; the arguments come last and may, so they keep the rest
                    if (key.StartsWith("EditorRule", StringComparison.Ordinal) &&
                        int.TryParse(key.Substring("EditorRule".Length), NumberStyles.Integer,
                            CultureInfo.InvariantCulture, out var rule))
                    {
                        var parts = value.Split(new[] { '|' }, 3);
                        if (parts.Length >= 2 && parts[0].Trim().Length > 0 && parts[1].Trim().Length > 0)
                            editors[rule] = new EditorRule(parts[0].Trim(), parts[1].Trim(),
                                parts.Length > 2 ? parts[2].Trim() : string.Empty);
                        break;
                    }
                    // Favorite3=Name|Path - a path can never hold '|', so the last one splits
                    if (key.StartsWith("Favorite", StringComparison.Ordinal) &&
                        int.TryParse(key.Substring("Favorite".Length), NumberStyles.Integer,
                            CultureInfo.InvariantCulture, out var slot))
                    {
                        var bar = value.LastIndexOf('|');
                        var favPath = bar >= 0 ? value.Substring(bar + 1).Trim() : value;
                        var favName = bar >= 0 ? value.Substring(0, bar).Trim() : string.Empty;
                        if (favPath.Length > 0) favorites[slot] = new Favorite(favName, favPath);
                        break;
                    }
                    if (key.StartsWith("CommandHistory", StringComparison.Ordinal) &&
                        int.TryParse(key.Substring("CommandHistory".Length), NumberStyles.Integer,
                            CultureInfo.InvariantCulture, out var index) && value.Length > 0)
                        history[index] = value;
                    break;
            }
        }

        CommandHistory.Clear();
        CommandHistory.AddRange(history.Values);
        Favorites.Clear();
        Favorites.AddRange(favorites.Values);
        EditorRules.Clear();
        EditorRules.AddRange(editors.Values);
        LeftRecent.Clear();
        LeftRecent.AddRange(leftRecent.Values);
        RightRecent.Clear();
        RightRecent.AddRange(rightRecent.Values);
    }

    /// <summary>"LeftRecent3" with the prefix "LeftRecent" gives 3.</summary>
    private static bool TryIndexed(string key, string prefix, out int index)
    {
        index = 0;
        return key.StartsWith(prefix, StringComparison.Ordinal) &&
               int.TryParse(key.Substring(prefix.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out index);
    }

    /// <summary>
    /// Writes the file. Next to the exe when that works, otherwise under %APPDATA%; the
    /// switch is remembered so the next save does not try the failing place again.
    /// </summary>
    public static void Save()
    {
        var sb = new StringBuilder();
        sb.AppendLine("# MHCommander settings - " + MainForm.Copyright);
        Put(sb, "DarkMode", DarkMode);
        Put(sb, "ShowHidden", ShowHidden);
        Put(sb, "ParallelCopy", ParallelCopy);
        if (WindowBounds is { } b)
            Put(sb, "WindowBounds", string.Join(",", new[] { b.X, b.Y, b.Width, b.Height }
                .Select(v => v.ToString(CultureInfo.InvariantCulture)).ToArray()));
        Put(sb, "WindowMaximized", WindowMaximized);
        if (SplitterRatio is { } ratio) Put(sb, "SplitterRatio", ratio.ToString("0.000", CultureInfo.InvariantCulture));
        Put(sb, "LeftPath", LeftPath ?? string.Empty);
        Put(sb, "RightPath", RightPath ?? string.Empty);
        Put(sb, "LeftSort", LeftSort.ToString());
        Put(sb, "LeftAscending", LeftAscending);
        Put(sb, "RightSort", RightSort.ToString());
        Put(sb, "RightAscending", RightAscending);
        Put(sb, "Editor", Editor);
        for (var i = 0; i < EditorRules.Count; i++)
        {
            var r = EditorRules[i];
            Put(sb, "EditorRule" + i.ToString(CultureInfo.InvariantCulture), r.Masks + "|" + r.Program + "|" + r.Arguments);
        }
        Put(sb, "StartMenuOffered", StartMenuOffered);
        Put(sb, "CheckUpdates", CheckUpdates);
        if (UpdateUrl is { } updateUrl) Put(sb, "UpdateUrl", updateUrl);
        for (var i = 0; i < LeftRecent.Count; i++)
            Put(sb, "LeftRecent" + i.ToString(CultureInfo.InvariantCulture), LeftRecent[i]);
        for (var i = 0; i < RightRecent.Count; i++)
            Put(sb, "RightRecent" + i.ToString(CultureInfo.InvariantCulture), RightRecent[i]);
        for (var i = 0; i < Favorites.Count; i++)
            Put(sb, "Favorite" + i.ToString(CultureInfo.InvariantCulture), Favorites[i].Name + "|" + Favorites[i].Path);
        for (var i = 0; i < CommandHistory.Count; i++)
            Put(sb, "CommandHistory" + i.ToString(CultureInfo.InvariantCulture), CommandHistory[i]);

        var text = sb.ToString();
        if (Location.Length == 0) Location = Portable;

        if (TryWrite(Location, text)) return;

        // the portable place is read-only - fall back to the profile and stay there
        if (!string.Equals(Location, Roaming, StringComparison.OrdinalIgnoreCase) && TryWrite(Roaming, text))
        {
            Note = $"Settings go to {Roaming} - the folder next to the exe is not writable.";
            Location = Roaming;
        }
    }

    /// <summary>Adds a command to the history: newest last, no duplicates, bounded.</summary>
    public static void Remember(string command)
    {
        CommandHistory.RemoveAll(c => string.Equals(c, command, StringComparison.OrdinalIgnoreCase));
        CommandHistory.Add(command);
        while (CommandHistory.Count > HistoryLength) CommandHistory.RemoveAt(0);
    }

    private static bool TryWrite(string path, string text)
    {
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            // Written beside and swapped in: a crash or a full disk in the middle of the
            // write left an empty ini, and every setting with it.
            var temp = path + ".tmp";
            File.WriteAllText(temp, text, new UTF8Encoding(false));
            try
            {
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            catch (Exception ex) when (ex is IOException or PlatformNotSupportedException)
            {
                // a file system without replace (some shares) - the plain way, as before
                File.Copy(temp, path, true);
                File.Delete(temp);
            }
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or NotSupportedException)
        {
            return false;
        }
    }

    private static void Put(StringBuilder sb, string key, bool value) => Put(sb, key, value ? "1" : "0");

    private static void Put(StringBuilder sb, string key, string value) =>
        sb.Append(key).Append('=').AppendLine(value);

    private static bool Bool(string value, bool fallback) =>
        value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase) ? true
        : value == "0" || value.Equals("false", StringComparison.OrdinalIgnoreCase) ? false
        : fallback;

    private static SortKey Sort(string value, SortKey fallback) =>
        Enum.TryParse<SortKey>(value, true, out var key) ? key : fallback;

    private static Rectangle? Rect(string value)
    {
        var parts = value.Split(',');
        if (parts.Length != 4) return null;
        var n = new int[4];
        for (var i = 0; i < 4; i++)
            if (!int.TryParse(parts[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n[i])) return null;
        if (n[2] < 200 || n[3] < 200) return null;
        return new Rectangle(n[0], n[1], n[2], n[3]);
    }
}

/// <summary>One Ctrl+D entry. An empty name shows the folder's own name instead.</summary>
internal sealed record Favorite(string Name, string Path)
{
    public string Caption
    {
        get
        {
            if (Name.Length > 0) return Name;
            var trimmed = Path.TrimEnd('\\');
            var slash = trimmed.LastIndexOf('\\');
            return slash >= 0 && slash < trimmed.Length - 1 ? trimmed.Substring(slash + 1) : Path;
        }
    }
}
