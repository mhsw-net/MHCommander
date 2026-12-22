namespace MHCommander;

/// <summary>
/// F1 - the list of keyboard shortcuts, in the house style. Rows come from a table so a
/// new shortcut is one line here; the layout sizes itself from the text, never from
/// pixel guesses, so it survives a 125 or 150 % display.
/// </summary>
internal sealed class HelpForm : ThemedForm
{
    /// <summary>The paragraph at the bottom, next to the link the coffee cup opens.</summary>
    private const string Thanks =
        "MHCommander is free, and it stays free. If it earned its place on your machine, you can "
        + "buy me a coffee - that is what pays for the evenings that go into these tools. "
        + "Thank you!";

    /// <summary>
    /// The update check, spelled out: exactly what leaves the machine and how to stop it.
    /// The web page says the same thing - keep the two in step.
    /// </summary>
    private const string Updates =
        "When it starts, MHCommander asks www.mhsw.net once whether a newer version exists. "
        + "The request carries only the program name, its version and the Windows build number - "
        + "nothing about you, your files or your computer - and the server keeps a count of these "
        + "checks, not of who made them. To switch it off, right-click in a panel and choose "
        + "Check for updates at start; nothing is sent then.";

    /// <summary>An empty key marks a group heading rather than a shortcut.</summary>
    private static readonly (string Key, string What)[] Rows =
    {
        ("", "Moving around"),
        ("Tab", "Switch to the other panel"),
        ("Enter", "Open the folder or run the file - a ZIP opens in the panel like a folder, a shortcut to a folder goes there"),
        ("Inside a ZIP", "Read only: browse it, F3 / F4 / Enter work on an unpacked copy, F5 unpacks into the other panel, Space adds up a folder"),
        ("Backspace / Ctrl+PgUp", "Go up one folder"),
        ("Ctrl+PgDn", "Into the folder under the cursor"),
        ("Typing", "Goes straight to the command line - type cd .. and press Enter"),
        ("Alt+letters", "Jump to the next name that starts with them"),
        ("Alt+F1", "Pick a drive for the left panel"),
        ("Alt+F2", "Pick a drive for the right panel"),
        ("Phone on a cable", "Listed after the drives - browse it, F5 / F6 copy to and from it, F7 and F8 work there too; Enter, F3 and F4 open a copy fetched to the disk"),
        ("Ctrl+P", @"Type a path - also \\server or \\server\share"),
        ("Ctrl+Left", "Show this folder in the other panel"),
        ("Alt+Left / Right", "Back and forward through the folders this panel has been in"),
        ("Alt+Down", "The folders this panel was in last - 1..9 jumps there"),
        ("Ctrl+D", "Favorite folders - 1..9 jumps there; add the current folder or edit the list"),
        ("Ctrl+S", "Filter the list by a mask - *.cs, report*, or part of a name. Esc clears it"),
        ("Ctrl+F3 .. Ctrl+F6", "Sort by name, extension, size, date - again to flip"),
        ("Alt+F7", "Find files - by mask, size, date and text inside; Enter on a hit puts the cursor on it"),

        ("", "Marking files"),
        ("Space", "Mark or unmark the file under the cursor; on a folder, work out its size"),
        ("Insert", "Mark and step down"),
        ("Shift+Up / Down", "Mark on the way"),
        ("Ctrl+A", "Mark everything"),
        ("Numpad + / -", "Mark or unmark by a mask"),
        ("Numpad *", "Invert the marks"),
        ("Alt+Shift+Enter", "Work out the size of every folder in the panel"),
        ("Shift+F2", "Compare the panels - marks on each side what the other lacks or has older; F5 then copies just those"),

        ("", "Function keys"),
        ("F1", "This help"),
        ("F2", "Reread the panel"),
        ("F3", "View the file - a picture as a picture, Left / Right (or a click on the preview at the side) the previous and next picture of the panel (HEIC needs the HEVC Video Extensions from the Store); documents (DOCX, ODT, PPTX, ODP, EPUB, RTF) open as readable text, programs and certificates as their details, fonts as a sample, JSON and XML indented - D gets back to that view; Ctrl+F finds, W wraps, A / H / I text, hex or picture"),
        ("F4", "Edit the file - which editor for which files: right-click, Editors for F4 (Notepad by default)"),
        ("Shift+F4", "New file - it is created and opened in its editor"),
        ("F5", "Copy - destination and the parallel option are asked first; F2 there runs it in the background, F3 puts it in the queue (it starts when no other copying is running); Pause in the progress window holds it until Resume"),
        ("Alt+F5", "Pack into a ZIP file - into the other panel by default; F2 there packs in the background, F3 puts it in the queue"),
        ("F6", "Move or rename - instant when it stays on one disk"),
        ("Shift+F6", "Rename in place"),
        ("F7", "New folder"),
        ("F8 / Del", "Delete to the recycle bin - Enter confirms (for good it cancels), F2 deletes in the background"),
        ("F2 on a share", "Quick parallel delete - 8 files at once, much faster over the network; a click on the progress stops it"),
        ("Shift+F8 / Shift+Del", "Delete for good, no recycle bin"),
        ("F9", "Reread the panel"),
        ("F10", "Quit"),

        ("", "Clipboard, drag and drop"),
        ("Ctrl+C / Ctrl+X", "Copy or cut the files to the clipboard - Explorer can paste them"),
        ("Ctrl+V", "Paste files from the clipboard into this folder"),
        ("Ctrl+Shift+C", "Copy the full paths as text"),
        ("Drag", "Drag files to the other panel or to Explorer - Shift moves, otherwise it copies"),

        ("", "Command line and shell"),
        ("Ctrl+Enter", "Put the name under the cursor on the command line"),
        ("Ctrl+Shift+Enter", "Put the full path on the command line"),
        ("Ctrl+E", "The command history as a list - 1..9 puts a line back on the command line"),
        ("Enter there", "Run it in the active folder - cd and a drive letter move the panel; a leading space keeps the console open"),
        ("Ctrl+T", "Open a console in the active folder"),
        ("PowerShell tile", "At the end of the command line: PowerShell as administrator in the active folder"),
        ("Alt+Enter", "Properties"),
        ("Right click / Shift+F10", "The menu with all of the above, Check for updates among them"),
        ("Run as administrator", "In that menu: start the program or script under the cursor elevated - Windows asks first"),
        ("Switch to admin", "Top bar: reopen MHCommander as administrator on the same folders - for other users' profiles and system folders. Drives mapped without admin may be missing there"),

        ("", "Panels and options"),
        ("Ctrl+R", "Reread the panel"),
        ("Ctrl+U", "Swap the panels"),
        ("Ctrl+H", "Show or hide hidden files"),
        ("Esc", "Close this window")
    };

    public HelpForm()
    {
        Text = "Keyboard shortcuts";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = MaximizeBox = false;
        ShowIcon = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Theme.Plane;
        Font = Theme.UiFont;
        KeyPreview = true;

        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(LogicalToDeviceUnits(16))
        };
        // The list has grown past one screen at 125 %, so it stands in two halves side by
        // side: key, text, a gap, key, text. The split falls on a group heading near the middle.
        grid.ColumnCount = 5;
        for (var c = 0; c < 5; c++) grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        // the heading nearest the middle, in either direction, so the halves come out even
        var split = Rows.Length;
        for (var i = 1; i < Rows.Length; i++)
            if (Rows[i].Key.Length == 0 && Math.Abs(i - Rows.Length / 2) < Math.Abs(split - Rows.Length / 2)) split = i;

        var row = 0;
        var maxRow = 0;
        for (var i = 0; i < Rows.Length; i++)
        {
            if (i == split) { maxRow = Math.Max(maxRow, row); row = 0; }
            var (key, what) = Rows[i];
            var column = i < split ? 0 : 3;
            if (row >= grid.RowStyles.Count) grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            if (key.Length == 0)
            {
                // group heading: one accented label spanning both columns, with air above
                // it unless it is the first line in the window
                var head = NewLabel(what, Theme.Accent, Theme.UiBold);
                head.Margin = new Padding(0, row == 0 ? 0 : LogicalToDeviceUnits(14), 0, LogicalToDeviceUnits(4));
                grid.Controls.Add(head, column, row);
                grid.SetColumnSpan(head, 2);
            }
            else
            {
                var left = NewLabel(key, Theme.Ink, Theme.UiBold);
                left.Margin = new Padding(0, LogicalToDeviceUnits(2), LogicalToDeviceUnits(22), LogicalToDeviceUnits(2));
                grid.Controls.Add(left, column, row);
                var text = NewLabel(what, Theme.Muted, Theme.UiFont);
                text.MaximumSize = new Size(LogicalToDeviceUnits(360), 0);   // long lines wrap
                text.Margin = new Padding(0, LogicalToDeviceUnits(2), column == 0 ? LogicalToDeviceUnits(36) : 0, LogicalToDeviceUnits(2));
                grid.Controls.Add(text, column + 1, row);
            }

            row++;
        }

        var close = new ThemeButton
        {
            Text = "Close",
            DialogResult = DialogResult.OK,
            AutoSize = true,
            FlatStyle = FlatStyle.Flat,
            BackColor = Theme.ButtonFace,
            ForeColor = Theme.Ink,
            Anchor = AnchorStyles.Right,
            Margin = new Padding(LogicalToDeviceUnits(16), LogicalToDeviceUnits(4), LogicalToDeviceUnits(16), LogicalToDeviceUnits(12))
        };
        close.FlatAppearance.BorderColor = Theme.ButtonEdge;
        close.Padding = new Padding(LogicalToDeviceUnits(14), LogicalToDeviceUnits(3), LogicalToDeviceUnits(14), LogicalToDeviceUnits(3));

        // outer column: the grid, the support block, the update note, then the button
        // pinned bottom right. Not docked on purpose: a docked child is always exactly
        // the client area, so a window taller than the screen would clip its end instead
        // of scrolling - AutoScroll only sees content that is bigger than the client.
        var outer = new TableLayoutPanel
        {
            Location = new Point(0, 0),
            ColumnCount = 1,
            RowCount = 4,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink
        };
        for (int i = 0; i < 4; i++) outer.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        outer.Controls.Add(grid, 0, 0);
        outer.Controls.Add(BuildSupport(), 0, 1);
        outer.Controls.Add(BuildUpdates(), 0, 2);
        outer.Controls.Add(close, 0, 3);

        Controls.Add(outer);
        AcceptButton = close;
        CancelButton = close;

        // the window is exactly as big as the text inside it - up to the screen, past
        // which it scrolls instead of losing the Close button below the edge
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        AutoScroll = true;
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        MaximumSize = new Size(area.Width - LogicalToDeviceUnits(40), area.Height - LogicalToDeviceUnits(40));
    }

    /// <summary>
    /// The last block in the window: why the coffee cup is in the toolbar, and the
    /// address it leads to. The link opens the same page the cup does. The grid above
    /// carries its own padding, so this one has to repeat the side margins itself.
    /// </summary>
    private Control BuildSupport()
    {
        var block = new TableLayoutPanel
        {
            ColumnCount = 1,
            RowCount = 3,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = new Padding(LogicalToDeviceUnits(16), LogicalToDeviceUnits(4),
                                 LogicalToDeviceUnits(16), 0)
        };
        for (int i = 0; i < 3; i++) block.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var head = NewLabel("Support", Theme.Accent, Theme.UiBold);
        head.Margin = new Padding(0, 0, 0, LogicalToDeviceUnits(4));
        block.Controls.Add(head, 0, 0);

        // wraps instead of stretching the window into one unreadable line
        var words = NewLabel(Thanks, Theme.Ink, Theme.UiFont);
        words.MaximumSize = new Size(LogicalToDeviceUnits(520), 0);
        block.Controls.Add(words, 0, 1);

        var link = new LinkLabel
        {
            Text = SupportButton.Url,
            AutoSize = true,
            Font = Theme.UiFont,
            LinkColor = Theme.Accent,
            ActiveLinkColor = Theme.Accent,
            VisitedLinkColor = Theme.Accent,
            LinkBehavior = LinkBehavior.HoverUnderline,
            Margin = new Padding(0, LogicalToDeviceUnits(6), 0, 0)
        };
        link.LinkClicked += (_, _) => SupportButton.OpenPage(this);
        block.Controls.Add(link, 0, 2);

        return block;
    }

    /// <summary>
    /// Under the support block: the one paragraph about the update check. A program that
    /// talks to a server at start owes the user a plain statement of what it says.
    /// </summary>
    private Control BuildUpdates()
    {
        var block = new TableLayoutPanel
        {
            ColumnCount = 1,
            RowCount = 2,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = new Padding(LogicalToDeviceUnits(16), LogicalToDeviceUnits(14),
                                 LogicalToDeviceUnits(16), 0)
        };
        for (int i = 0; i < 2; i++) block.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var head = NewLabel("Updates and privacy", Theme.Accent, Theme.UiBold);
        head.Margin = new Padding(0, 0, 0, LogicalToDeviceUnits(4));
        block.Controls.Add(head, 0, 0);

        var words = NewLabel(Updates, Theme.Ink, Theme.UiFont);
        words.MaximumSize = new Size(LogicalToDeviceUnits(520), 0);
        block.Controls.Add(words, 0, 1);

        return block;
    }

    private static Label NewLabel(string text, Color colour, Font font) => new()
    {
        Text = text,
        ForeColor = colour,
        Font = font,
        AutoSize = true,
        Margin = new Padding(0, 2, 0, 2)
    };

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (!VerticalScroll.Visible) return;
        // taller than the screen: the vertical bar takes its width off the client, which
        // would call up a horizontal bar as well. The size is final by now, so AutoSize
        // can go and the window gets the bar's width back
        AutoSize = false;
        Width += SystemInformation.VerticalScrollBarWidth;
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        // the focus lands on Close as the window comes up, which scrolls the content a
        // few lines down - back to the top, so the first heading is the first thing seen
        if (VerticalScroll.Visible) AutoScrollPosition = Point.Empty;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        // F1 closes it again, so the same key toggles the window
        if (keyData == Keys.F1) { Close(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}
