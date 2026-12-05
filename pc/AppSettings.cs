using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PowerClick;

internal sealed class PairedDevice
{
    public string Name { get; set; } = "";

    /// <summary>SHA-256 des Geräteschlüssels (Base64). Der Schlüssel selbst liegt nur auf dem Handy.</summary>
    public string TokenHash { get; set; } = "";

    public DateTime PairedAt { get; set; }
    public DateTime LastSeen { get; set; }
}

/// <summary>Einstellungen in %APPDATA%\PowerClick\settings.json.</summary>
internal sealed class AppSettings
{
    public const int PinLength = 6;

    public string Pin { get; set; } = "";
    public bool UsePowerPoint { get; set; } = true;
    public bool HideOnConnect { get; set; } = true;
    public List<PairedDevice> PairedDevices { get; set; } = [];

    private static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PowerClick");
    private static string FilePath => Path.Combine(Folder, "settings.json");

    public static AppSettings Load()
    {
        AppSettings? settings = null;
        if (File.Exists(FilePath))
        {
            // Kurz gesperrt (z. B. Virenscanner)? Ein paar Mal versuchen, statt alles neu anzulegen.
            for (int attempt = 0; attempt < 5 && settings == null; attempt++)
            {
                try
                {
                    settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath));
                    break;
                }
                catch (IOException)
                {
                    Thread.Sleep(200);
                }
                catch (Exception ex) when (ex is JsonException or UnauthorizedAccessException)
                {
                    break;
                }
            }

            if (settings == null)
            {
                // Nicht lesbar: beiseitelegen statt überschreiben, damit nichts verloren geht.
                try
                {
                    File.Copy(FilePath, Path.Combine(Folder, $"settings.broken-{DateTime.Now:yyyyMMdd-HHmmss}.json"), overwrite: true);
                }
                catch (Exception)
                {
                    // dann eben nicht
                }
            }
        }

        settings ??= new AppSettings();
        settings.PairedDevices ??= [];
        if (!IsValidPin(settings.Pin))
        {
            settings.Pin = NewPin();
            settings.Save();
        }
        return settings;
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            string temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, FilePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Einstellungen sind nicht kritisch – dann eben nur für diese Sitzung.
        }
    }

    public static string NewPin() =>
        RandomNumberGenerator.GetInt32(0, (int)Math.Pow(10, PinLength)).ToString(new string('0', PinLength));

    private static bool IsValidPin(string? pin) => pin is { Length: PinLength } && pin.All(char.IsAsciiDigit);
}

/// <summary>
/// PIN und gekoppelte Handys – threadsicher, weil Server-Threads und das Fenster gleichzeitig zugreifen.
/// Die PIN wird nur zum Koppeln gebraucht; danach meldet sich das Handy mit einem 256-Bit-Schlüssel an.
/// </summary>
internal sealed class PairingStore(AppSettings settings)
{
    private const int MaxDevices = 20;
    private readonly object _lock = new();

    public event Action? Changed;

    public string Pin
    {
        get { lock (_lock) return settings.Pin; }
    }

    public int DeviceCount
    {
        get { lock (_lock) return settings.PairedDevices.Count; }
    }

    public bool PinMatches(string? pin)
    {
        byte[] expected = Encoding.ASCII.GetBytes(Pin);
        byte[] actual = Encoding.ASCII.GetBytes(pin ?? "");
        return CryptographicOperations.FixedTimeEquals(expected, actual);
    }

    /// <summary>Koppelt ein Gerät und gibt seinen neuen Schlüssel zurück (wird nur einmal übertragen).</summary>
    public string Pair(string deviceName)
    {
        string token = Base64Url(RandomNumberGenerator.GetBytes(32));
        lock (_lock)
        {
            var now = DateTime.UtcNow;
            settings.PairedDevices.Add(new PairedDevice
            {
                Name = deviceName,
                TokenHash = Hash(token),
                PairedAt = now,
                LastSeen = now,
            });
            // Liste begrenzen: am längsten nicht gesehene Geräte fliegen raus.
            if (settings.PairedDevices.Count > MaxDevices)
            {
                settings.PairedDevices = settings.PairedDevices
                    .OrderByDescending(d => d.LastSeen)
                    .Take(MaxDevices)
                    .ToList();
            }
            settings.Save();
        }
        Changed?.Invoke();
        return token;
    }

    /// <returns>Das gekoppelte Gerät oder null, wenn der Schlüssel unbekannt ist.</returns>
    public PairedDevice? Authenticate(string token)
    {
        byte[] hash = Convert.FromBase64String(Hash(token));
        lock (_lock)
        {
            PairedDevice? match = null;
            foreach (PairedDevice device in settings.PairedDevices)
            {
                byte[] stored;
                try { stored = Convert.FromBase64String(device.TokenHash); }
                catch (FormatException) { continue; }
                if (CryptographicOperations.FixedTimeEquals(stored, hash)) match = device;
            }
            if (match != null && DateTime.UtcNow - match.LastSeen > TimeSpan.FromHours(1))
            {
                match.LastSeen = DateTime.UtcNow;
                settings.Save();
            }
            return match;
        }
    }

    /// <summary>Speichert die übrigen Einstellungen – über dieselbe Sperre, damit nichts verloren geht.</summary>
    public void SaveSettings()
    {
        lock (_lock) settings.Save();
    }

    /// <summary>Neue PIN und alle Handys entkoppeln – für den Fall, dass die PIN in falsche Hände geraten ist.</summary>
    public void ResetPinAndUnpairAll()
    {
        lock (_lock)
        {
            settings.Pin = AppSettings.NewPin();
            settings.PairedDevices.Clear();
            settings.Save();
        }
        Changed?.Invoke();
    }

    private static string Hash(string token) => Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
