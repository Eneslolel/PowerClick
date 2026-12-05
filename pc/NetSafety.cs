using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace PowerClick;

/// <summary>Hilfen, um nur Geräte aus dem lokalen Netz zuzulassen, und für sichere Eingaben.</summary>
internal static class NetSafety
{
    private static readonly object CacheLock = new();
    private static (IPAddress Address, IPAddress Mask)[] _localSubnets = [];
    private static DateTime _cacheTime;

    /// <summary>
    /// true für Loopback, private Bereiche (RFC 1918), Link-Local, CGNAT (Hotspots, Tailscale) und
    /// alles im selben Subnetz wie eine eigene Netzwerkkarte. Damit ist PowerClick aus dem Internet
    /// nicht erreichbar, selbst wenn der PC eine öffentliche IP hat.
    /// </summary>
    public static bool IsLocalNetwork(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address)) return true;
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
            return address.IsIPv6LinkLocal || address.IsIPv6UniqueLocal;
        if (address.AddressFamily != AddressFamily.InterNetwork) return false;

        byte[] b = address.GetAddressBytes();
        bool privateRange =
            b[0] == 10 ||
            (b[0] == 172 && b[1] is >= 16 and <= 31) ||
            (b[0] == 192 && b[1] == 168) ||
            (b[0] == 169 && b[1] == 254) ||
            (b[0] == 100 && b[1] is >= 64 and <= 127);
        return privateRange || IsInLocalSubnet(b);
    }

    private static bool IsInLocalSubnet(byte[] remote)
    {
        foreach ((IPAddress own, IPAddress mask) in LocalSubnets())
        {
            byte[] o = own.GetAddressBytes();
            byte[] m = mask.GetAddressBytes();
            bool same = true;
            for (int i = 0; i < 4; i++)
            {
                if ((o[i] & m[i]) != (remote[i] & m[i])) { same = false; break; }
            }
            if (same) return true;
        }
        return false;
    }

    private static (IPAddress, IPAddress)[] LocalSubnets()
    {
        lock (CacheLock)
        {
            if (DateTime.UtcNow - _cacheTime < TimeSpan.FromSeconds(30)) return _localSubnets;
            var list = new List<(IPAddress, IPAddress)>();
            foreach (NetworkInterface nic in SafeInterfaces())
            {
                // Während ein VPN auf- oder abbaut, verschwinden Adapter mitten in der Abfrage –
                // dann diesen Adapter überspringen statt abzubrechen.
                try
                {
                    if (nic.OperationalStatus != OperationalStatus.Up) continue;
                    foreach (UnicastIPAddressInformation info in nic.GetIPProperties().UnicastAddresses)
                    {
                        if (info.Address.AddressFamily == AddressFamily.InterNetwork && info.IPv4Mask is { } mask &&
                            !mask.Equals(IPAddress.Any))
                        {
                            list.Add((info.Address, mask));
                        }
                    }
                }
                catch (Exception)
                {
                    // nächster Adapter
                }
            }
            _localSubnets = list.ToArray();
            _cacheTime = DateTime.UtcNow;
            return _localSubnets;
        }
    }

    /// <summary>Alle Netzwerkadapter – leer statt Exception, falls Windows gerade umbaut.</summary>
    public static NetworkInterface[] SafeInterfaces()
    {
        try { return NetworkInterface.GetAllNetworkInterfaces(); }
        catch (Exception) { return []; }
    }

    // Adapter gängiger VPN-Programme. Tailscale/ZeroTier sind bewusst nicht dabei: Sie blockieren das
    // lokale Netz nicht.
    private static readonly string[] VpnHints =
    [
        "nordlynx", "wireguard", "tap-windows", "openvpn", "protonvpn", "mullvad", "surfshark", "expressvpn",
        "cyberghost", "windscribe", "private internet access", "hotspot shield", "pangp", "anyconnect",
        "fortinet", "forticlient", "sonicwall", "globalprotect",
    ];

    /// <summary>Name des aktiven VPN-Adapters, falls eines verbunden ist. VPNs blockieren oft das lokale Netz.</summary>
    public static string? ActiveVpnName()
    {
        foreach (NetworkInterface nic in SafeInterfaces())
        {
            try
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                string text = (nic.Name + " " + nic.Description).ToLowerInvariant();
                if (text.Contains("tailscale") || text.Contains("zerotier")) continue;
                if (VpnHints.Any(text.Contains)) return nic.Name;
            }
            catch (Exception)
            {
                // nächster Adapter
            }
        }
        return null;
    }

    /// <summary>
    /// Gerätenamen vom Handy anzeigetauglich machen: keine Steuer- und Formatzeichen
    /// (z. B. Rechts-nach-links-Umschaltung zum Verschleiern), höchstens 40 Zeichen.
    /// </summary>
    public static string CleanDisplayName(string? name, string fallback)
    {
        if (string.IsNullOrWhiteSpace(name)) return fallback;
        var sb = new StringBuilder();
        TextElementEnumerator elements = StringInfo.GetTextElementEnumerator(name);
        int count = 0;
        while (elements.MoveNext() && count < 40)
        {
            string element = elements.GetTextElement();
            UnicodeCategory category = CharUnicodeInfo.GetUnicodeCategory(element, 0);
            if (category is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.Surrogate
                or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned or UnicodeCategory.LineSeparator
                or UnicodeCategory.ParagraphSeparator)
            {
                continue;
            }
            sb.Append(element);
            count++;
        }
        string cleaned = sb.ToString().Trim();
        return cleaned.Length == 0 ? fallback : cleaned;
    }
}

/// <summary>
/// Liest Zeilen (UTF-8, '\n') aus einem Stream – mit Obergrenze. StreamReader.ReadLine würde
/// eine endlose Zeile ohne Umbruch komplett in den Speicher lesen.
/// </summary>
internal sealed class BoundedLineReader(Stream stream, int maxLineBytes)
{
    private readonly byte[] _buffer = new byte[4096];
    private readonly MemoryStream _line = new();
    private int _start;
    private int _end;

    /// <returns>Die Zeile ohne Umbruch, oder null am Ende des Streams.</returns>
    /// <exception cref="InvalidDataException">Zeile zu lang.</exception>
    public async Task<string?> ReadLineAsync(CancellationToken ct)
    {
        _line.SetLength(0);
        while (true)
        {
            int newline = Array.IndexOf(_buffer, (byte)'\n', _start, _end - _start);
            if (newline >= 0)
            {
                Append(_start, newline - _start);
                _start = newline + 1;
                return Encoding.UTF8.GetString(_line.GetBuffer(), 0, (int)_line.Length).TrimEnd('\r');
            }

            Append(_start, _end - _start);
            _start = _end = 0;
            int read = await stream.ReadAsync(_buffer, ct);
            if (read == 0) return null;
            _end = read;
        }
    }

    private void Append(int offset, int count)
    {
        if (count <= 0) return;
        if (_line.Length + count > maxLineBytes) throw new InvalidDataException("Zeile zu lang");
        _line.Write(_buffer, offset, count);
    }
}
