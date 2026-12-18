namespace VoiceBar;

internal static class Program
{
    [STAThread]
    private static int Main()
    {
        using var mutex = new Mutex(initiallyOwned: true, @"Local\VoiceBar.SingleInstance", out bool first);
        if (!first)
        {
            MessageBox.Show(Strings.AlreadyRunning, "VoiceBar", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 0;
        }

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        // Any unexpected error: log it and close cleanly instead of leaving a broken window behind.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
        {
            Log.Error("Unexpected error", e.Exception);
            Application.Exit();
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Log.Error("Fatal error", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Error("Background task error", e.Exception);
            e.SetObserved();
        };

        Application.Run(new TrayApp());
        return 0;
    }
}
