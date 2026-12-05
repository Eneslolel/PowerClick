using System.Collections.Concurrent;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using System.Text.Json;

namespace PowerClick;

/// <summary>
/// Protokoll v2 – TLS über TCP, eine JSON-Nachricht pro Zeile (UTF-8):
///   Handy → PC:  {"t":"hello","v":2,"name":"Pixel 9","pin":"123456"}     (erstes Koppeln)
///                {"t":"hello","v":2,"name":"Pixel 9","token":"…"}        (danach)
///                {"t":"cmd","c":"next"}   (next, prev, start, resume, end, black, white)
///                {"t":"ping"}
///   PC → Handy:  {"t":"welcome","name":"DESKTOP-1","v":2[,"token":"…"]}  (token nur beim Koppeln)
///                {"t":"denied","reason":"pin"|"blocked"|"unpaired"|"version"|"auth"}
///                {"t":"ack","c":"next","ok":true,"via":"powerpoint"|"keyboard"}
///                {"t":"status","available":true,"running":true,"slide":3,"total":12,"notes":"…","screen":"normal","title":"…"}
///                {"t":"pong"}
/// Suche: UDP "POWERCLICK_DISCOVER" (aufgefüllt auf ≥ 256 Bytes, damit die Antwort nie größer ist
/// als die Anfrage) an Port 50502 → {"t":"here","name":"…","port":50501,"v":2,"id":"…"}
/// Das Handy prüft beim TLS-Handshake den Schlüssel-Fingerabdruck des PCs (gemerkt beim Koppeln).
/// </summary>
internal sealed class ClickerServer : IDisposable
{
    public const int TcpPort = 50501;
    public const int DiscoveryPort = 50502;
    private const string DiscoveryRequest = "POWERCLICK_DISCOVER";
    private const int ProtocolVersion = 2;

    private const int MaxOpenConnections = 32;
    private const int MaxPendingPerAddress = 3;
    private const int MaxSessions = 10;
    private const int MaxClientLineBytes = 4096;
    private static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(15);

    private readonly IPAddress _bindAddress;
    private readonly CommandExecutor _executor;
    private readonly PairingStore _pairing;
    private readonly TlsIdentity _identity;
    private readonly AuthThrottle _throttle = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly ConcurrentDictionary<Guid, Session> _sessions = new();
    private readonly ConcurrentDictionary<IPAddress, int> _pendingPerAddress = new();
    private readonly ConcurrentDictionary<IPAddress, DateTime> _attemptLogged = new();
    private TcpListener? _listener;
    private UdpClient? _udp;
    private int _openConnections;

    public ClickerServer(IPAddress bindAddress, CommandExecutor executor, PairingStore pairing, TlsIdentity identity)
    {
        _bindAddress = bindAddress;
        _executor = executor;
        _pairing = pairing;
        _identity = identity;
        _throttle.PairingLocked += () => Log?.Invoke(Strings.LogPairingLocked);
    }

    /// <summary>Wird von Hintergrund-Threads ausgelöst.</summary>
    public event Action<string>? Log;

    /// <summary>Wird von Hintergrund-Threads ausgelöst.</summary>
    public event Action? SessionsChanged;

    public IReadOnlyList<string> ConnectedDevices =>
        _sessions.Values.OrderBy(s => s.ConnectedAt).Select(s => s.DeviceName).ToList();

    /// <exception cref="SocketException">Port belegt.</exception>
    public void Start()
    {
        // ExclusiveAddressUse: kein anderes Programm kann sich auf denselben Port setzen und Verbindungen abgreifen.
        _listener = new TcpListener(_bindAddress, TcpPort) { ExclusiveAddressUse = true };
        _listener.Start();
        _ = AcceptLoopAsync(_listener, _cts.Token);

        try
        {
            var udp = new UdpClient(AddressFamily.InterNetwork) { ExclusiveAddressUse = true };
            udp.Client.Bind(new IPEndPoint(_bindAddress, DiscoveryPort));
            DisableUdpConnectionReset(udp);
            _udp = udp;
            _ = DiscoveryLoopAsync(udp, _cts.Token);
        }
        catch (SocketException)
        {
            Log?.Invoke(Strings.LogDiscoveryUnavailable);
        }

        _executor.StatusChanged += OnStatusChanged;
    }

    /// <summary>Nach "Neue PIN": alle Handys trennen, die Schlüssel sind ohnehin ungültig.</summary>
    public void DisconnectAll()
    {
        _throttle.ResetPairingLock();
        foreach (Session session in _sessions.Values) session.Close();
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(ct);
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (SocketException) { continue; }
            catch (Exception ex)
            {
                // Unerwartet (z. B. während Netzwerkadapter umgebaut werden): protokollieren und
                // weitermachen – die Annahmeschleife darf nie stillschweigend enden.
                ErrorLog.Write("accept", ex);
                try { await Task.Delay(500, ct); } catch (OperationCanceledException) { break; }
                continue;
            }

            try
            {
                IPAddress remote = ((IPEndPoint)client.Client.RemoteEndPoint!).Address.MapToIPv4();
                if (!NetSafety.IsLocalNetwork(remote))
                {
                    client.Dispose();
                    continue;
                }
                if (Interlocked.Increment(ref _openConnections) > MaxOpenConnections)
                {
                    Interlocked.Decrement(ref _openConnections);
                    client.Dispose();
                    continue;
                }
                if (!TryReservePending(remote))
                {
                    Interlocked.Decrement(ref _openConnections);
                    client.Dispose();
                    continue;
                }

                _ = Task.Run(async () =>
                {
                    try { await HandleClientAsync(client, remote, ct); }
                    finally { Interlocked.Decrement(ref _openConnections); }
                });
            }
            catch (Exception ex)
            {
                // z. B. Gegenstelle sofort wieder weg, bevor ihre Adresse gelesen werden konnte
                client.Dispose();
                if (ex is not SocketException and not ObjectDisposedException) ErrorLog.Write("accept", ex);
            }
        }
    }

    /// <summary>
    /// Abgebrochene Verbindungsversuche (TLS-Fehler, keine Anmeldung) im Verlauf zeigen – höchstens einmal
    /// pro Minute und Adresse. Hilft bei der Fehlersuche: Steht hier nichts, kommt das Handy gar nicht
    /// bis zum PC (WLAN, VPN, Firewall).
    /// </summary>
    private void NoteFailedAttempt(IPAddress remote)
    {
        if (_cts.IsCancellationRequested) return;
        DateTime now = DateTime.UtcNow;
        if (_attemptLogged.Count > 256) _attemptLogged.Clear();
        if (_attemptLogged.TryGetValue(remote, out DateTime last) && now - last < TimeSpan.FromMinutes(1)) return;
        _attemptLogged[remote] = now;
        Log?.Invoke(Strings.LogAttemptFailed(remote.ToString()));
    }

    /// <summary>Höchstens 3 noch nicht angemeldete Verbindungen pro Adresse (gegen Blockieren aller Plätze).</summary>
    private bool TryReservePending(IPAddress remote)
    {
        if (_pendingPerAddress.AddOrUpdate(remote, 1, (_, n) => n + 1) <= MaxPendingPerAddress) return true;
        ReleasePending(remote);
        return false;
    }

    private void ReleasePending(IPAddress remote)
    {
        _pendingPerAddress.AddOrUpdate(remote, 0, (_, n) => Math.Max(0, n - 1));
        _pendingPerAddress.TryRemove(new KeyValuePair<IPAddress, int>(remote, 0));
    }

    private async Task HandleClientAsync(TcpClient client, IPAddress remote, CancellationToken ct)
    {
        Session? session = null;
        bool pending = true;
        using (client)
        {
            try
            {
                client.NoDelay = true;
                using var ssl = new SslStream(client.GetStream(), leaveInnerStreamOpen: false);
                using (var handshakeCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    handshakeCts.CancelAfter(HandshakeTimeout);
                    await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                    {
                        ServerCertificate = _identity.Certificate,
                        ClientCertificateRequired = false,
                        EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                        CertificateRevocationCheckMode = System.Security.Cryptography.X509Certificates.X509RevocationMode.NoCheck,
                    }, handshakeCts.Token);
                }

                var reader = new BoundedLineReader(ssl, MaxClientLineBytes);
                var candidate = new Session(client, ssl, remote);

                string? helloLine = await ReadLineAsync(reader, HandshakeTimeout, ct);
                if (helloLine == null || !Hello.TryParse(helloLine, out Hello hello))
                {
                    NoteFailedAttempt(remote);
                    return;
                }

                if (hello.Version < ProtocolVersion)
                {
                    await DenyAsync(candidate, "version");
                    return;
                }

                string deviceName = NetSafety.CleanDisplayName(hello.Name, remote.ToString());
                string? newToken = null;

                if (_throttle.IsBlocked(remote))
                {
                    await DenyAsync(candidate, "blocked");
                    return;
                }
                if (_sessions.Count >= MaxSessions)
                {
                    await DenyAsync(candidate, "busy");
                    return;
                }

                if (hello.Token != null)
                {
                    if (_pairing.Authenticate(hello.Token) == null)
                    {
                        _throttle.RegisterFailure(remote, countGlobally: false);
                        Log?.Invoke(Strings.LogUnknownDevice(deviceName, remote.ToString()));
                        await DenyAsync(candidate, "unpaired");
                        return;
                    }
                }
                else if (hello.Pin != null)
                {
                    if (_throttle.IsPairingLocked)
                    {
                        await DenyAsync(candidate, "blocked");
                        return;
                    }
                    if (!_pairing.PinMatches(hello.Pin))
                    {
                        bool nowBlocked = _throttle.RegisterFailure(remote, countGlobally: true);
                        Log?.Invoke(nowBlocked ? Strings.LogBlocked(remote.ToString()) : Strings.LogWrongPin(remote.ToString()));
                        await DenyAsync(candidate, nowBlocked ? "blocked" : "pin");
                        return;
                    }
                    newToken = _pairing.Pair(deviceName);
                    Log?.Invoke(Strings.LogPaired(deviceName));
                }
                else
                {
                    await DenyAsync(candidate, "auth");
                    return;
                }

                _throttle.RegisterSuccess(remote);

                // Ab hier angemeldet: zählt nicht mehr gegen das Limit für unangemeldete Verbindungen.
                ReleasePending(remote);
                pending = false;

                candidate.DeviceName = deviceName;
                session = candidate;
                _sessions[session.Id] = session;

                await session.SendAsync(Json(new { t = "welcome", name = Environment.MachineName, v = ProtocolVersion, token = newToken }));
                await session.SendAsync(StatusJson(_executor.CurrentStatus));
                Log?.Invoke(Strings.LogConnected(session.DeviceName, remote.ToString()));
                _executor.ActiveClients = _sessions.Count;
                SessionsChanged?.Invoke();

                while (!ct.IsCancellationRequested)
                {
                    string? line = await ReadLineAsync(reader, IdleTimeout, ct);
                    if (line == null) break;
                    await HandleMessageAsync(session, line);
                }
            }
            catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException
                                           or OperationCanceledException or InvalidOperationException
                                           or AuthenticationException or InvalidDataException)
            {
                // Verbindung weg, TLS-Fehler oder Unsinn vom Gegenüber – einfach schließen.
                if (session == null) NoteFailedAttempt(remote);
            }
            catch (Exception ex)
            {
                // Unerwartet – Verbindung schließen, Server läuft weiter.
                ErrorLog.Write("client", ex);
            }
            finally
            {
                if (pending) ReleasePending(remote);
                if (session != null && _sessions.TryRemove(session.Id, out _))
                {
                    Log?.Invoke(Strings.LogDisconnected(session.DeviceName));
                    _executor.ActiveClients = _sessions.Count;
                    SessionsChanged?.Invoke();
                }
            }
        }
    }

    private static async Task DenyAsync(Session session, string reason)
    {
        await session.SendAsync(Json(new { t = "denied", reason }));
        await session.ShutdownAsync();
    }

    private async Task HandleMessageAsync(Session session, string line)
    {
        string? type;
        string? command;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(line);
            JsonElement root = doc.RootElement;
            type = GetString(root, "t");
            command = GetString(root, "c");
        }
        catch (JsonException)
        {
            return;
        }

        switch (type)
        {
            case "ping":
                await session.SendAsync("{\"t\":\"pong\"}");
                break;

            case "cmd" when command != null:
                CommandResult result = await _executor.ExecuteAsync(command);
                string safeCommand = Array.IndexOf(CommandExecutor.Commands, command) >= 0 ? command : "unknown";
                await session.SendAsync(Json(new { t = "ack", c = safeCommand, ok = result.Ok, via = result.Via }));
                if (result.Ok) Log?.Invoke(Strings.LogCommand(command, session.DeviceName, result.Via));
                break;
        }
    }

    private void OnStatusChanged(PresentationStatus status)
    {
        string json = StatusJson(status);
        foreach (Session session in _sessions.Values)
        {
            _ = session.TrySendAsync(json);
        }
    }

    private async Task DiscoveryLoopAsync(UdpClient udp, CancellationToken ct)
    {
        byte[] reply = Encoding.UTF8.GetBytes(Json(new
        {
            t = "here",
            name = Environment.MachineName,
            port = TcpPort,
            v = ProtocolVersion,
            id = _identity.Id,
        }));
        byte[] prefix = Encoding.ASCII.GetBytes(DiscoveryRequest);

        while (!ct.IsCancellationRequested)
        {
            UdpReceiveResult request;
            try
            {
                request = await udp.ReceiveAsync(ct);
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (SocketException) { continue; }
            catch (Exception ex)
            {
                ErrorLog.Write("discovery", ex);
                try { await Task.Delay(500, ct); } catch (OperationCanceledException) { break; }
                continue;
            }

            try
            {
                // Nur lokale Anfragen, und nur wenn die Anfrage mindestens so groß ist wie die Antwort –
                // so lässt sich PowerClick nicht als Verstärker für Angriffe auf Dritte missbrauchen.
                if (request.Buffer.Length < reply.Length) continue;
                if (!request.Buffer.AsSpan().StartsWith(prefix)) continue;
                if (!NetSafety.IsLocalNetwork(request.RemoteEndPoint.Address)) continue;

                await udp.SendAsync(reply, request.RemoteEndPoint, ct);
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (SocketException) { /* Antwort nicht zustellbar – egal */ }
            catch (Exception ex)
            {
                ErrorLog.Write("discovery", ex);
            }
        }
    }

    private static async Task<string?> ReadLineAsync(BoundedLineReader reader, TimeSpan timeout, CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);
        try
        {
            return await reader.ReadLineAsync(timeoutCts.Token);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    private static string? GetString(JsonElement root, string name) =>
        root.ValueKind == JsonValueKind.Object &&
        root.TryGetProperty(name, out JsonElement value) &&
        value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static string StatusJson(PresentationStatus s) => Json(new
    {
        t = "status",
        available = s.Available,
        running = s.Running,
        slide = s.Slide,
        total = s.Total,
        notes = s.Notes,
        screen = s.Screen,
        title = s.Title,
    });

    private static string Json(object value) => JsonSerializer.Serialize(value);

    private static void DisableUdpConnectionReset(UdpClient udp)
    {
        // Verhindert, dass ICMP "Port unreachable" den UDP-Empfang mit einer Exception abbricht.
        const int SIO_UDP_CONNRESET = -1744830452;
        try { udp.Client.IOControl(SIO_UDP_CONNRESET, [0, 0, 0, 0], null); }
        catch (Exception) { /* nicht kritisch */ }
    }

    public void Dispose()
    {
        _executor.StatusChanged -= OnStatusChanged;
        _cts.Cancel();
        try { _listener?.Stop(); } catch (SocketException) { }
        _udp?.Dispose();
        foreach (Session session in _sessions.Values) session.Close();
    }

    private readonly record struct Hello(int Version, string? Name, string? Pin, string? Token)
    {
        public static bool TryParse(string line, out Hello hello)
        {
            hello = default;
            try
            {
                using JsonDocument doc = JsonDocument.Parse(line);
                JsonElement root = doc.RootElement;
                if (GetString(root, "t") != "hello") return false;
                int version = root.TryGetProperty("v", out JsonElement v) && v.ValueKind == JsonValueKind.Number &&
                              v.TryGetInt32(out int parsed)
                    ? parsed
                    : 1;
                hello = new Hello(version, GetString(root, "name"), GetString(root, "pin"), GetString(root, "token"));
                return true;
            }
            catch (JsonException)
            {
                return false;
            }
        }
    }

    private sealed class Session(TcpClient client, SslStream stream, IPAddress address)
    {
        private readonly SemaphoreSlim _writeLock = new(1, 1);

        public Guid Id { get; } = Guid.NewGuid();
        public DateTime ConnectedAt { get; } = DateTime.UtcNow;
        public IPAddress Address { get; } = address;
        public string DeviceName { get; set; } = address.ToString();

        public async Task SendAsync(string json)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(json + "\n");
            await _writeLock.WaitAsync();
            try
            {
                await stream.WriteAsync(bytes);
                await stream.FlushAsync();
            }
            finally
            {
                _writeLock.Release();
            }
        }

        public async Task TrySendAsync(string json)
        {
            try { await SendAsync(json); }
            catch (Exception) { Close(); }
        }

        /// <summary>Sauberes TLS- und TCP-Ende, damit die letzte Nachricht sicher ankommt.</summary>
        public async Task ShutdownAsync()
        {
            try { await stream.ShutdownAsync(); } catch (Exception) { }
            try { client.Client.Shutdown(SocketShutdown.Send); } catch (Exception) { }
        }

        public void Close()
        {
            try { client.Close(); } catch (Exception) { }
        }
    }
}

/// <summary>
/// Bremst PIN-Raten: pro Adresse 5 Fehlversuche, dann 5 Minuten Sperre. Zusätzlich global
/// (gegen Angreifer mit vielen IP-Adressen): 20 falsche PINs in 10 Minuten sperren das Koppeln
/// für 10 Minuten. Bereits gekoppelte Handys sind davon nicht betroffen.
/// </summary>
internal sealed class AuthThrottle
{
    private const int MaxFailuresPerAddress = 5;
    private const int MaxGlobalFailures = 20;
    private const int MaxTrackedAddresses = 1024;
    private static readonly TimeSpan AddressBlock = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan GlobalWindow = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan GlobalLock = TimeSpan.FromMinutes(10);

    private readonly object _lock = new();
    private readonly Dictionary<IPAddress, (int Count, DateTime BlockedUntil, DateTime LastFailure)> _addresses = new();
    private readonly Queue<DateTime> _globalFailures = new();
    private DateTime _pairingLockedUntil;

    public event Action? PairingLocked;

    public bool IsPairingLocked
    {
        get { lock (_lock) return _pairingLockedUntil > DateTime.UtcNow; }
    }

    public bool IsBlocked(IPAddress address)
    {
        lock (_lock)
        {
            return _addresses.TryGetValue(address, out var state) && state.BlockedUntil > DateTime.UtcNow;
        }
    }

    /// <returns>true, wenn die Adresse jetzt gesperrt ist.</returns>
    public bool RegisterFailure(IPAddress address, bool countGlobally)
    {
        bool lockedNow = false;
        bool blocked;
        lock (_lock)
        {
            DateTime now = DateTime.UtcNow;
            Prune(now);

            _addresses.TryGetValue(address, out var state);
            if (state.BlockedUntil != default && state.BlockedUntil <= now) state = default; // Sperre abgelaufen
            state.Count++;
            state.LastFailure = now;
            if (state.Count >= MaxFailuresPerAddress) state.BlockedUntil = now + AddressBlock;
            _addresses[address] = state;
            blocked = state.BlockedUntil > now;

            if (countGlobally)
            {
                _globalFailures.Enqueue(now);
                while (_globalFailures.Count > 0 && now - _globalFailures.Peek() > GlobalWindow) _globalFailures.Dequeue();
                if (_globalFailures.Count >= MaxGlobalFailures && _pairingLockedUntil <= now)
                {
                    _pairingLockedUntil = now + GlobalLock;
                    _globalFailures.Clear();
                    lockedNow = true;
                }
            }
        }
        if (lockedNow) PairingLocked?.Invoke();
        return blocked;
    }

    public void RegisterSuccess(IPAddress address)
    {
        lock (_lock) _addresses.Remove(address);
    }

    public void ResetPairingLock()
    {
        lock (_lock)
        {
            _pairingLockedUntil = default;
            _globalFailures.Clear();
        }
    }

    private void Prune(DateTime now)
    {
        if (_addresses.Count < MaxTrackedAddresses) return;
        foreach (IPAddress stale in _addresses
                     .Where(a => a.Value.BlockedUntil <= now && now - a.Value.LastFailure > TimeSpan.FromMinutes(30))
                     .Select(a => a.Key)
                     .ToList())
        {
            _addresses.Remove(stale);
        }
        if (_addresses.Count >= MaxTrackedAddresses)
        {
            // Immer noch voll (viele Adressen gleichzeitig): die ältesten Einträge verwerfen.
            foreach (IPAddress oldest in _addresses.OrderBy(a => a.Value.LastFailure).Take(_addresses.Count / 2)
                         .Select(a => a.Key).ToList())
            {
                _addresses.Remove(oldest);
            }
        }
    }
}
