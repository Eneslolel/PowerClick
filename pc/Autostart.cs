using Microsoft.Win32;

namespace PowerClick;

/// <summary>
/// "Mit Windows starten" über HKCU\...\Run – nur für den eigenen Benutzer, keine Adminrechte nötig.
/// Beim Autostart läuft PowerClick unsichtbar im Infobereich (Argument --tray).
/// </summary>
internal static class Autostart
{
    public const string TrayArgument = "--tray";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "PowerClick";

    public static bool IsEnabled
    {
        get
        {
            try
            {
                using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKey);
                return key?.GetValue(ValueName) is string;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    /// <returns>false, wenn die Registry nicht geändert werden konnte.</returns>
    public static bool Set(bool enabled)
    {
        try
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled && Environment.ProcessPath is { } exe)
                key.SetValue(ValueName, $"\"{exe}\" {TrayArgument}");
            else
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Wurde die EXE verschoben, zeigt der Autostart sonst ins Leere.</summary>
    public static void RefreshPath()
    {
        if (IsEnabled) Set(true);
    }
}

/// <summary>
/// Unerwartete Fehler in %APPDATA%\PowerClick\error.log festhalten (max. ~256 KB), damit sich
/// Probleme später nachvollziehen lassen. Enthält keine PINs oder Schlüssel.
/// </summary>
internal static class ErrorLog
{
    private static readonly object Lock = new();

    public static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PowerClick", "error.log");

    public static void Write(string context, Exception ex)
    {
        try
        {
            lock (Lock)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                var info = new FileInfo(FilePath);
                if (info.Exists && info.Length > 256 * 1024) File.Move(FilePath, FilePath + ".old", overwrite: true);
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{context}] {ex}{Environment.NewLine}{Environment.NewLine}");
            }
        }
        catch (Exception)
        {
            // Protokollieren darf nie selbst Probleme machen.
        }
    }
}
