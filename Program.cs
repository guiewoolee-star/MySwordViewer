namespace MySwordViewer;

static class Program
{
    /// <summary>
    ///  The main entry point for the application.
    /// </summary>
    [STAThread]
    static void Main(string[] args)
    {
        // WebView2's default user-data folder is locked per process — a second
        // instance would fail to initialize it. Allow only one instance.
        using var mutex = new Mutex(true, @"Local\MySwordViewer.SingleInstance", out var created);
        if (!created)
        {
            // Bring the existing window to the front.
            foreach (var p in System.Diagnostics.Process.GetProcessesByName("MySwordViewer"))
            {
                if (p.MainWindowHandle != IntPtr.Zero)
                {
                    SetForegroundWindow(p.MainWindowHandle);
                    break;
                }
            }
            return;
        }

        Lang.Detect();
        ApplicationConfiguration.Initialize();
        Application.ThreadException += (_, e) =>
            MessageBox.Show(e.Exception.Message, Lang.T("appError"),
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        Application.Run(new MainForm(args));
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
}
