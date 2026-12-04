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
            MessageBox.Show(Strings.AlreadyRunning, "PowerClick", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 0;
        }

        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
        return 0;
    }
}
