namespace FluxFlow;

static class Program
{
    [STAThread]
    static void Main()
    {
        // Only one copy of THIS launcher at a time.
        using var appLock = new Mutex(true, @"Local\FluxFlowLauncher.SingleInstance", out bool isFirst);
        if (!isFirst)
        {
            MessageBox.Show("FluxFlow is already running.", "FluxFlow",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        ApplicationConfiguration.Initialize();

        // If something goes wrong, say so and write it to a log instead of silently closing.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => ReportCrash(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => ReportCrash(e.ExceptionObject as Exception);

        // The window is a web page shown by the Microsoft Edge WebView2 Runtime: without it, say where to get it.
        string? missing = WebViewHost.MissingRuntimeMessage();
        if (missing != null)
        {
            MessageBox.Show(missing, "FluxFlow", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        try
        {
            Application.Run(new MainForm());
        }
        catch (Exception ex)
        {
            ReportCrash(ex);
        }
    }

    static void ReportCrash(Exception? ex)
    {
        string details = ex?.ToString() ?? "Unknown error";
        string logPath = Path.Combine(AppPaths.DataDir, "crash.log");

        try
        {
            File.AppendAllText(logPath,
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}{Environment.NewLine}{details}{Environment.NewLine}{Environment.NewLine}");
        }
        catch
        {
            // Nothing more we can do if the log can't be written.
        }

        try
        {
            MessageBox.Show(
                "FluxFlow ran into an error:\n\n" + (ex?.Message ?? details) +
                "\n\nDetails were saved to:\n" + logPath,
                "FluxFlow", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        catch
        {
            // Ignore: showing the message is best effort.
        }
    }
}
