namespace PowerClick;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // Erhöht gestartet, nur um die Firewall-Freigabe einzurichten – kein Fenster.
        if (args.Length > 0 && args[0] == Firewall.ElevatedArgument)
            return Firewall.Apply(args.Length > 1 ? args[1] : null);

        using var mutex = new Mutex(initiallyOwned: true, @"Local\PowerClick.Receiver", out bool isFirstInstance);
        if (!isFirstInstance)
        {
            // Beim Autostart nicht stören, wenn schon eine Instanz läuft.
            if (!args.Contains(Autostart.TrayArgument))
                MessageBox.Show(Strings.AlreadyRunning, "PowerClick", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 0;
        }

        // Ein unerwarteter Fehler soll PowerClick nicht beenden (sonst ist mitten im Vortrag die
        // Fernbedienung weg), sondern nur protokolliert werden.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => ErrorLog.Write("UI", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex) ErrorLog.Write("fatal", ex);
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            ErrorLog.Write("task", e.Exception);
            e.SetObserved();
        };

        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm(startInTray: args.Contains(Autostart.TrayArgument)));
        return 0;
    }
}
