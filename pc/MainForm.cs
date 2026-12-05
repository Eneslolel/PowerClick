using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace PowerClick;

internal sealed class MainForm : Form
{
    private static readonly Color Ink = Color.FromArgb(0x1B, 0x1F, 0x2A);
    private static readonly Color Muted = Color.FromArgb(0x6B, 0x72, 0x80);
    private static readonly Color Online = Color.FromArgb(0x16, 0xA3, 0x4A);
    private static readonly Color AccentDark = Color.FromArgb(0xB4, 0x5F, 0x06);
    private static readonly Color PinBackground = Color.FromArgb(0xFF, 0xF4, 0xE0);
    private const int MaxLogEntries = 300;

    private readonly AppSettings _settings;
    private readonly PairingStore _pairing;
    private readonly CommandExecutor _executor;
    private readonly ClickerServer _server;
    private readonly NotifyIcon _tray;
    private readonly ToolTip _toolTip = new();

    private readonly Label _statusDot = new();
    private readonly Label _statusText = new();
    private readonly Label _pinValue = new();
    private readonly Label _pcValue = new();
    private readonly Label _ipValue = new();
    private readonly Label _pairedValue = new();
    private readonly CheckBox _usePowerPoint = new();
    private readonly CheckBox _hideOnConnect = new();
    private readonly ListBox _log = new();
    private readonly TableLayoutPanel _firewallBanner = new();
    private readonly Button _firewallFixButton = new();
    private readonly System.Windows.Forms.Timer _firewallTimer = new() { Interval = 10_000 };

    private readonly CheckBox _autostart = new();
    private readonly TableLayoutPanel _vpnBanner = new();
    private readonly Label _vpnTitle = new();
    private readonly bool _dryRun;
    private readonly bool _startInTray;
    private bool _servicesStarted;

    private int _lastDeviceCount;
    private bool _trayHintShown;
    private bool _firewallCheckRunning;
    private bool _firewallFixRunning;
    private FirewallStatus? _lastFirewallStatus;
    private string? _lastVpn;

    /// <param name="startInTray">Autostart mit Windows: kein Fenster, nur das Symbol im Infobereich.</param>
    public MainForm(bool startInTray = false)
    {
        _settings = AppSettings.Load();

        // Nur für Tests: POWERCLICK_DRYRUN=1 führt nichts aus, POWERCLICK_BIND=127.0.0.1 lauscht nur lokal.
        bool dryRun = Environment.GetEnvironmentVariable("POWERCLICK_DRYRUN") == "1";
        _dryRun = dryRun;
        IPAddress bind = IPAddress.TryParse(Environment.GetEnvironmentVariable("POWERCLICK_BIND"), out IPAddress? parsed)
            ? parsed
            : IPAddress.Any;

        _executor = new CommandExecutor(dryRun) { UsePowerPoint = _settings.UsePowerPoint };
        _pairing = new PairingStore(_settings);
        _pairing.Changed += () => RunOnUi(UpdatePairing);
        _server = new ClickerServer(bind, _executor, _pairing, TlsIdentity.LoadOrCreate());
        _server.Log += message => RunOnUi(() => AddLog(message));
        _server.SessionsChanged += () => RunOnUi(OnSessionsChanged);

        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = dryRun ? "PowerClick (Testmodus)" : "PowerClick";
        Icon = AppIcon.Load();
        Font = new Font("Segoe UI", 10F);
        BackColor = Color.White;
        ForeColor = Ink;
        ClientSize = new Size(470, 660);
        StartPosition = FormStartPosition.CenterScreen;
        BuildLayout();
        ResumeLayout(false);
        PerformLayout();

        _tray = new NotifyIcon
        {
            Icon = AppIcon.Load(SystemInformation.SmallIconSize),
            Text = "PowerClick",
            Visible = true,
            ContextMenuStrip = BuildTrayMenu(),
        };
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) RestoreFromTray();
        };

        _startInTray = startInTray;
        if (startInTray) _trayHintShown = true;
    }

    /// <summary>Beim Autostart das Fenster gar nicht erst zeigen – nur die Dienste starten.</summary>
    protected override void SetVisibleCore(bool value)
    {
        if (value && _startInTray && !_servicesStarted)
        {
            if (!IsHandleCreated) CreateHandle();
            StartServices();
            base.SetVisibleCore(false);
            return;
        }
        base.SetVisibleCore(value);
    }

    private void BuildLayout()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            Padding = new Padding(24, 18, 24, 20),
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

        var title = new Label
        {
            Text = "PowerClick",
            AutoSize = true,
            Font = new Font("Segoe UI Semibold", 20F),
            Margin = new Padding(0),
        };
        var subtitle = new Label
        {
            Text = Strings.Subtitle,
            AutoSize = true,
            ForeColor = Muted,
            Margin = new Padding(2, 0, 0, 14),
        };

        // Status
        var statusRow = new FlowLayoutPanel
        {
            AutoSize = true,
            WrapContents = false,
            Margin = new Padding(0, 0, 0, 14),
        };
        _statusDot.Text = "●";
        _statusDot.AutoSize = true;
        _statusDot.ForeColor = Muted;
        _statusDot.Margin = new Padding(0, 0, 2, 0);
        _statusText.Text = Strings.Waiting;
        _statusText.AutoSize = true;
        _statusText.Margin = new Padding(0);
        statusRow.Controls.Add(_statusDot);
        statusRow.Controls.Add(_statusText);

        // Warnung, falls die Firewall blockiert (nur sichtbar, wenn nötig)
        _firewallBanner.AutoSize = true;
        _firewallBanner.ColumnCount = 2;
        _firewallBanner.RowCount = 2;
        _firewallBanner.Dock = DockStyle.Fill;
        _firewallBanner.BackColor = Color.FromArgb(0xFD, 0xE8, 0xE8);
        _firewallBanner.Padding = new Padding(14, 10, 12, 10);
        _firewallBanner.Margin = new Padding(0, 0, 0, 14);
        _firewallBanner.Visible = false;
        _firewallBanner.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        _firewallBanner.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var bannerTitle = new Label
        {
            Text = "⚠  " + Strings.FirewallBannerTitle,
            AutoSize = true,
            ForeColor = Color.FromArgb(0x9F, 0x12, 0x12),
            Font = new Font(Font, FontStyle.Bold),
            Margin = new Padding(0, 0, 0, 2),
        };
        var bannerText = new Label
        {
            Text = Strings.FirewallBannerText,
            AutoSize = true,
            ForeColor = Color.FromArgb(0x7A, 0x1F, 0x1F),
            Margin = new Padding(0),
        };
        _firewallFixButton.Text = Strings.FirewallFixButton;
        _firewallFixButton.AutoSize = true;
        _firewallFixButton.Anchor = AnchorStyles.Right;
        _firewallFixButton.Margin = new Padding(8, 0, 0, 0);
        _firewallFixButton.BackColor = Color.White;
        _firewallFixButton.UseVisualStyleBackColor = false;
        _firewallFixButton.Click += async (_, _) => await FixFirewallAsync();
        _firewallBanner.Controls.Add(bannerTitle, 0, 0);
        _firewallBanner.Controls.Add(bannerText, 0, 1);
        _firewallBanner.Controls.Add(_firewallFixButton, 1, 0);
        _firewallBanner.SetRowSpan(_firewallFixButton, 2);

        // PIN-Karte
        var pinCard = new TableLayoutPanel
        {
            AutoSize = true,
            ColumnCount = 2,
            RowCount = 2,
            Dock = DockStyle.Fill,
            BackColor = PinBackground,
            Padding = new Padding(16, 10, 16, 12),
            Margin = new Padding(0, 0, 0, 14),
        };
        pinCard.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        pinCard.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var pinCaption = new Label { Text = Strings.PinCaption, AutoSize = true, ForeColor = AccentDark, Margin = new Padding(0) };
        _pinValue.AutoSize = true;
        _pinValue.Font = new Font("Segoe UI Semibold", 32F);
        _pinValue.Margin = new Padding(0);
        var newPin = new Button
        {
            Text = Strings.NewPin,
            AutoSize = true,
            Anchor = AnchorStyles.Right,
            Margin = new Padding(8, 0, 0, 0),
            BackColor = Color.White,
            UseVisualStyleBackColor = false,
        };
        newPin.Click += (_, _) =>
        {
            if (MessageBox.Show(this, Strings.ResetConfirm, "PowerClick", MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }
            _pairing.ResetPinAndUnpairAll();
            _server.DisconnectAll();
            AddLog(Strings.LogReset);
        };
        pinCard.Controls.Add(pinCaption, 0, 0);
        pinCard.SetColumnSpan(pinCaption, 2);
        pinCard.Controls.Add(_pinValue, 0, 1);
        pinCard.Controls.Add(newPin, 1, 1);

        // PC-Name und IP
        var info = new TableLayoutPanel
        {
            AutoSize = true,
            ColumnCount = 2,
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 0, 10),
        };
        info.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        info.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        _pcValue.AutoSize = true;
        _pcValue.Margin = new Padding(6, 0, 0, 4);
        _pcValue.Font = new Font(Font, FontStyle.Bold);
        _ipValue.AutoSize = true;
        _ipValue.Margin = new Padding(6, 0, 0, 0);
        _ipValue.Font = new Font(Font, FontStyle.Bold);
        info.Controls.Add(Caption(Strings.ThisPc), 0, 0);
        info.Controls.Add(_pcValue, 1, 0);
        info.Controls.Add(Caption(Strings.IpAddress), 0, 1);
        info.Controls.Add(_ipValue, 1, 1);
        _pairedValue.AutoSize = true;
        _pairedValue.Margin = new Padding(6, 4, 0, 0);
        info.Controls.Add(Caption(Strings.Paired), 0, 2);
        info.Controls.Add(_pairedValue, 1, 2);

        // Optionen
        _usePowerPoint.Text = Strings.UsePowerPoint;
        _usePowerPoint.AutoSize = true;
        _usePowerPoint.Checked = _settings.UsePowerPoint;
        _usePowerPoint.Margin = new Padding(0, 4, 0, 2);
        _usePowerPoint.CheckedChanged += (_, _) =>
        {
            _settings.UsePowerPoint = _usePowerPoint.Checked;
            _executor.UsePowerPoint = _usePowerPoint.Checked;
            _pairing.SaveSettings();
        };
        _toolTip.AutoPopDelay = 20000;
        _toolTip.SetToolTip(_usePowerPoint, Strings.UsePowerPointTip);

        _hideOnConnect.Text = Strings.HideOnConnect;
        _hideOnConnect.AutoSize = true;
        _hideOnConnect.Checked = _settings.HideOnConnect;
        _hideOnConnect.Margin = new Padding(0, 2, 0, 2);
        _hideOnConnect.CheckedChanged += (_, _) =>
        {
            _settings.HideOnConnect = _hideOnConnect.Checked;
            _pairing.SaveSettings();
        };

        _autostart.Text = Strings.Autostart;
        _autostart.AutoSize = true;
        _autostart.Checked = Autostart.IsEnabled;
        _autostart.Margin = new Padding(0, 2, 0, 2);
        _autostart.CheckedChanged += (_, _) =>
        {
            if (!Autostart.Set(_autostart.Checked)) _autostart.Checked = Autostart.IsEnabled;
        };

        // Hinweis, wenn ein VPN aktiv ist – das ist der häufigste Grund, warum das Handy nicht durchkommt.
        _vpnBanner.AutoSize = true;
        _vpnBanner.ColumnCount = 1;
        _vpnBanner.Dock = DockStyle.Fill;
        _vpnBanner.BackColor = Color.FromArgb(0xFF, 0xF3, 0xCD);
        _vpnBanner.Padding = new Padding(14, 10, 12, 10);
        _vpnBanner.Margin = new Padding(0, 0, 0, 14);
        _vpnBanner.Visible = false;
        _vpnTitle.AutoSize = true;
        _vpnTitle.ForeColor = Color.FromArgb(0x7A, 0x4D, 0x00);
        _vpnTitle.Font = new Font(Font, FontStyle.Bold);
        _vpnTitle.Margin = new Padding(0, 0, 0, 2);
        var vpnText = new Label
        {
            Text = Strings.VpnBannerText,
            AutoSize = true,
            MaximumSize = new Size(390, 0),
            ForeColor = Color.FromArgb(0x5C, 0x3B, 0x00),
            Margin = new Padding(0),
        };
        _vpnBanner.Controls.Add(_vpnTitle, 0, 0);
        _vpnBanner.Controls.Add(vpnText, 0, 1);

        var firewall = new LinkLabel
        {
            Text = Strings.FirewallLink,
            AutoSize = true,
            Margin = new Padding(0, 8, 0, 14),
            LinkColor = AccentDark,
            ActiveLinkColor = Ink,
        };
        firewall.LinkClicked += async (_, _) => await FixFirewallAsync();

        var logCaption = new Label
        {
            Text = Strings.Activity,
            AutoSize = true,
            Font = new Font(Font, FontStyle.Bold),
            Margin = new Padding(0, 0, 0, 4),
        };
        _log.Dock = DockStyle.Fill;
        _log.IntegralHeight = false;
        _log.BorderStyle = BorderStyle.FixedSingle;
        _log.ForeColor = Ink;
        _log.Margin = new Padding(0);

        Control[] rows =
        [
            title, subtitle, statusRow, _firewallBanner, _vpnBanner, pinCard, info,
            _usePowerPoint, _hideOnConnect, _autostart, firewall, logCaption, _log,
        ];
        root.RowCount = rows.Length;
        for (int i = 0; i < rows.Length; i++)
        {
            root.RowStyles.Add(i == rows.Length - 1 ? new RowStyle(SizeType.Percent, 100F) : new RowStyle(SizeType.AutoSize));
            root.Controls.Add(rows[i], 0, i);
        }
        Controls.Add(root);
    }

    private static Label Caption(string text) => new()
    {
        Text = text,
        AutoSize = true,
        ForeColor = Muted,
        Margin = new Padding(0, 0, 0, 4),
    };

    private ContextMenuStrip BuildTrayMenu()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add(Strings.Open, null, (_, _) => RestoreFromTray());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Strings.Exit, null, (_, _) => Close());
        return menu;
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        StartServices();
    }

    private void StartServices()
    {
        if (_servicesStarted) return;
        _servicesStarted = true;
        UpdatePairing();
        UpdateAddresses();
        NetworkChange.NetworkAddressChanged += OnNetworkChanged;

        try
        {
            _server.Start();
            _executor.Start();
            AddLog(Strings.LogStarted(ClickerServer.TcpPort));
        }
        catch (SocketException)
        {
            string message = Strings.PortInUse(ClickerServer.TcpPort);
            AddLog(message);
            MessageBox.Show(this, message, "PowerClick", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        if (!_dryRun) Autostart.RefreshPath();

        // Firewall und VPN regelmäßig prüfen – z. B. nachdem jemand die Windows-Abfrage beantwortet,
        // das WLAN gewechselt (anderes Netzwerkprofil) oder ein VPN eingeschaltet hat.
        _ = CheckEnvironmentAsync();
        _firewallTimer.Tick += async (_, _) => await CheckEnvironmentAsync();
        _firewallTimer.Start();
    }

    private void OnNetworkChanged(object? sender, EventArgs e) => RunOnUi(() =>
    {
        UpdateAddresses();
        _ = CheckEnvironmentAsync();
    });

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (WindowState == FormWindowState.Minimized && Visible)
        {
            Hide();
            if (!_trayHintShown)
            {
                _trayHintShown = true;
                _tray.ShowBalloonTip(3000, "PowerClick", Strings.TrayHint, ToolTipIcon.None);
            }
        }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
        _firewallTimer.Stop();
        _firewallTimer.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
        _server.Dispose();
        _executor.Dispose();
        base.OnFormClosed(e);
    }

    private void RestoreFromTray()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    private void OnSessionsChanged()
    {
        IReadOnlyList<string> devices = _server.ConnectedDevices;
        if (devices.Count == 0)
        {
            _statusDot.ForeColor = Muted;
            _statusText.Text = Strings.Waiting;
        }
        else
        {
            _statusDot.ForeColor = Online;
            _statusText.Text = Strings.ConnectedTo(string.Join(", ", devices));
        }
        UpdateTrayText(devices.Count);

        if (_lastDeviceCount == 0 && devices.Count > 0)
        {
            _tray.ShowBalloonTip(2500, "PowerClick", Strings.ConnectedTo(string.Join(", ", devices)), ToolTipIcon.None);
            _trayHintShown = true;
            // Fenster weg, damit die Präsentation wieder den Fokus hat.
            if (_settings.HideOnConnect && Visible && WindowState != FormWindowState.Minimized)
                WindowState = FormWindowState.Minimized;
        }
        _lastDeviceCount = devices.Count;
    }

    private void UpdatePairing()
    {
        string pin = _pairing.Pin;
        _pinValue.Text = pin.Length == 6 ? $"{pin[..3]} {pin[3..]}" : pin;
        _pairedValue.Text = Strings.PairedCount(_pairing.DeviceCount);
        UpdateTrayText(_lastDeviceCount);
    }

    private void UpdateTrayText(int deviceCount)
    {
        string text = deviceCount == 0 ? $"PowerClick – PIN {_pairing.Pin}" : $"PowerClick – {Strings.ConnectedCount(deviceCount)}";
        _tray.Text = text.Length > 63 ? text[..63] : text;
    }

    private void UpdateAddresses()
    {
        _pcValue.Text = Environment.MachineName;
        List<string> addresses = GetLocalAddresses();
        _ipValue.Text = addresses.Count == 0 ? Strings.NoNetwork : string.Join(Environment.NewLine, addresses.Take(3));
    }

    private static List<string> GetLocalAddresses()
    {
        var found = new List<(string Text, bool HasGateway, bool Virtual)>();
        foreach (NetworkInterface nic in NetSafety.SafeInterfaces())
        {
            // Adapter können mitten in der Abfrage verschwinden (VPN an/aus) – dann überspringen.
            try
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;

                IPInterfaceProperties props = nic.GetIPProperties();
                bool hasGateway = props.GatewayAddresses.Any(g =>
                    g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
                string description = (nic.Name + " " + nic.Description).ToLowerInvariant();
                bool isVirtual = description.Contains("virtual") || description.Contains("vethernet") ||
                                 description.Contains("hyper-v") || description.Contains("vmware") ||
                                 description.Contains("wsl") || description.Contains("docker");

                foreach (UnicastIPAddressInformation address in props.UnicastAddresses)
                {
                    if (address.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    string ip = address.Address.ToString();
                    if (ip.StartsWith("169.254.", StringComparison.Ordinal)) continue;
                    found.Add(($"{ip}  ({nic.Name})", hasGateway, isVirtual));
                }
            }
            catch (Exception)
            {
                // nächster Adapter
            }
        }
        return found
            .OrderBy(a => a.Virtual)
            .ThenByDescending(a => a.HasGateway)
            .Select(a => a.Text)
            .Distinct()
            .ToList();
    }

    private void AddLog(string message)
    {
        _log.Items.Insert(0, $"{DateTime.Now:HH:mm:ss}   {message}");
        while (_log.Items.Count > MaxLogEntries) _log.Items.RemoveAt(_log.Items.Count - 1);
    }

    private void RunOnUi(Action action)
    {
        if (IsDisposed || Disposing) return;
        try
        {
            if (InvokeRequired) BeginInvoke(action);
            else action();
        }
        catch (InvalidOperationException)
        {
            // Fenster wird gerade geschlossen.
        }
    }

    /// <summary>Prüft im Hintergrund Firewall und VPN und zeigt ggf. die passenden Hinweise.</summary>
    private async Task CheckEnvironmentAsync()
    {
        if (_firewallCheckRunning || IsDisposed) return;
        _firewallCheckRunning = true;
        try
        {
            (FirewallStatus status, string? vpn) = await Task.Run(() => (Firewall.Check(), NetSafety.ActiveVpnName()));
            if (IsDisposed) return;
            ShowFirewallStatus(status);
            ShowVpnStatus(vpn);
        }
        finally
        {
            _firewallCheckRunning = false;
        }
    }

    private void ShowVpnStatus(string? vpn)
    {
        _vpnBanner.Visible = vpn != null;
        if (vpn != null) _vpnTitle.Text = "⚠  " + Strings.VpnBannerTitle(vpn);
        if (vpn != _lastVpn)
        {
            if (vpn != null) AddLog(Strings.LogVpnActive(vpn));
            else if (_lastVpn != null) AddLog(Strings.LogVpnGone);
        }
        _lastVpn = vpn;
    }

    private void ShowFirewallStatus(FirewallStatus status)
    {
        if (status == FirewallStatus.Unknown) return; // lieber nichts anzeigen als etwas Falsches
        bool problem = status is FirewallStatus.Blocked or FirewallStatus.NotAllowed;
        _firewallBanner.Visible = problem;
        if (_lastFirewallStatus != status)
        {
            if (problem) AddLog(Strings.LogFirewallBlocked);
            else if (_lastFirewallStatus != null) AddLog(Strings.LogFirewallOk);
        }
        _lastFirewallStatus = status;
    }

    /// <summary>
    /// Startet PowerClick erhöht neu (UAC-Abfrage) mit "--firewall": Der Prozess entfernt alle Regeln
    /// für diese EXE – auch Blockier-Regeln von einem "Abbrechen" bei der Windows-Abfrage – und legt
    /// eine Freigabe für alle Netzwerkprofile an. Danach wird das Ergebnis nachgeprüft.
    /// </summary>
    private async Task FixFirewallAsync()
    {
        string? exe = Environment.ProcessPath;
        if (exe == null || _firewallFixRunning) return;
        _firewallFixRunning = true;
        _firewallFixButton.Enabled = false;
        string resultFile = Path.Combine(Path.GetTempPath(), $"powerclick-firewall-{Guid.NewGuid():N}.txt");
        try
        {
            int exitCode;
            try
            {
                using Process? process = Process.Start(new ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = $"{Firewall.ElevatedArgument} \"{resultFile}\"",
                    UseShellExecute = true,
                    Verb = "runas",
                });
                if (process == null) return;
                await process.WaitForExitAsync();
                exitCode = process.ExitCode;
            }
            catch (Win32Exception)
            {
                return; // UAC-Abfrage abgebrochen
            }

            FirewallStatus status = await Task.Run(Firewall.Check);
            ShowFirewallStatus(status);
            string detail = File.Exists(resultFile) ? File.ReadAllText(resultFile) : $"Exit-Code {exitCode}";

            if (status == FirewallStatus.Ok)
                MessageBox.Show(this, Strings.FirewallDone, "PowerClick", MessageBoxButtons.OK, MessageBoxIcon.Information);
            else if (exitCode == 2)
                MessageBox.Show(this, Strings.FirewallStillBlocked, "PowerClick", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            else
                MessageBox.Show(this, Strings.FirewallFailed(detail), "PowerClick", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            try { File.Delete(resultFile); } catch (Exception) { }
            _firewallFixButton.Enabled = true;
            _firewallFixRunning = false;
        }
    }
}

internal static class AppIcon
{
    public static Icon Load(Size? size = null)
    {
        using Stream? stream = typeof(AppIcon).Assembly.GetManifestResourceStream("PowerClick.app.ico");
        if (stream == null) return (Icon)SystemIcons.Application.Clone();
        return size is { } s ? new Icon(stream, s) : new Icon(stream);
    }
}
