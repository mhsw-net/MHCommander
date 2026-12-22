using Microsoft.Win32;

namespace MHCommander;

internal static class Program
{
    /// <summary>
    /// The Release value .NET Framework 4.8 writes; 4.8.1 and anything newer is higher.
    /// The list of these numbers is in the Microsoft docs under "Detect .NET Framework".
    /// </summary>
    private const int Net48Release = 528040;

    [STAThread]
    private static void Main()
    {
        if (!FrameworkIsNewEnough()) return;

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        // before the window exists, so nothing is listening for the change events yet
        Settings.Load();
        Theme.Mode = Settings.DarkMode ? ThemeMode.Dark : ThemeMode.Light;
        AppOptions.ShowHidden = Settings.ShowHidden;
        AppOptions.ParallelCopy = Settings.ParallelCopy;

        // A slip in one key handler must not end the program - and with it the copies
        // running in the background. It goes to the status line and the window lives on.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Report(e.Exception);
        // a faulted task nobody looked at is not a reason to do anything at all
        System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, e) => e.SetObserved();
        // Off the UI thread there is no carrying on - the runtime ends the process. At
        // least it says why, instead of the window just vanishing.
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            try
            {
                MessageBox.Show("MHCommander has to close:\r\n\r\n" + ((e.ExceptionObject as Exception)?.Message ?? "unknown error"),
                    "MHCommander", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch { /* nothing more can be done */ }
        };

        Application.Run(new MainForm());
    }

    private static void Report(Exception ex)
    {
        try
        {
            var main = Application.OpenForms.OfType<MainForm>().FirstOrDefault();
            if (main != null && !main.IsDisposed) main.ReportError(ex);
            else MessageBox.Show(ex.Message, "MHCommander", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        catch { /* reporting an error must not raise another */ }
    }

    /// <summary>
    /// Every 4.x release shares one CLR, so Windows happily starts this exe on 4.6 and
    /// then throws MissingMethodException deep inside the first window - the DPI calls
    /// this app leans on only exist from 4.7 on. Saying so up front is friendlier.
    ///
    /// With no 4.x at all the check never runs: Windows itself refuses to start the
    /// process and offers the download, which is the best that can be done from inside
    /// a managed exe.
    /// </summary>
    private static bool FrameworkIsNewEnough()
    {
        var release = 0;
        try
        {
            using var key = RegistryKey
                .OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32)
                .OpenSubKey(@"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full");
            if (key?.GetValue("Release") is int value) release = value;
        }
        catch
        {
            // an unreadable registry is not a reason to refuse to start
            return true;
        }

        if (release >= Net48Release) return true;

        MessageBox.Show(
            "MHCommander needs the .NET Framework 4.8, which ships with Windows 10 "
            + "version 1903 and every Windows 11.\r\n\r\n"
            + (release == 0
                ? "No .NET Framework 4 was found on this machine."
                : $"This machine has an older 4.x release ({release}).")
            + "\r\n\r\nIt can be installed from:\r\n"
            + "https://dotnet.microsoft.com/download/dotnet-framework/net48",
            "MHCommander",
            MessageBoxButtons.OK,
            MessageBoxIcon.Warning);

        return false;
    }
}
