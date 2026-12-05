using System.Globalization;

namespace PowerClick;

/// <summary>UI-Texte auf Deutsch oder Englisch, je nach Windows-Sprache.</summary>
internal static class Strings
{
    private static readonly bool German = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "de";

    private static string T(string de, string en) => German ? de : en;

    public static string Subtitle => T("Dein Handy als Präsentations-Fernbedienung", "Your phone as a presentation remote");
    public static string Waiting => T("Warte auf Verbindung vom Handy …", "Waiting for your phone to connect …");
    public static string ConnectedTo(string devices) => T($"Verbunden: {devices}", $"Connected: {devices}");
    public static string ConnectedCount(int n) => T(n == 1 ? "1 Gerät verbunden" : $"{n} Geräte verbunden", n == 1 ? "1 device connected" : $"{n} devices connected");
    public static string PinCaption => T("PIN für die App", "PIN for the app");
    public static string NewPin => T("Neue PIN", "New PIN");
    public static string ThisPc => T("Dieser PC:", "This PC:");
    public static string IpAddress => T("IP-Adresse:", "IP address:");
    public static string NoNetwork => T("keine Netzwerkverbindung", "no network connection");
    public static string UsePowerPoint => T("PowerPoint direkt steuern (empfohlen)", "Control PowerPoint directly (recommended)");
    public static string UsePowerPointTip => T(
        "Läuft eine PowerPoint-Bildschirmpräsentation, wird sie direkt gesteuert – auch wenn ein anderes Fenster im Vordergrund ist.\n" +
        "Foliennummer und Notizen werden dann ans Handy geschickt. Sonst werden Tastendrücke gesendet (Bild↓/Bild↑, F5, Esc, B, W).",
        "If a PowerPoint slide show is running it is controlled directly – even if another window has focus.\n" +
        "Slide number and notes are then sent to the phone. Otherwise key presses are sent (Page Down/Up, F5, Esc, B, W).");
    public static string HideOnConnect => T("Nach dem Verbinden in den Infobereich minimieren", "Minimize to tray after connecting");
    public static string FirewallLink => T("Keine Verbindung? Firewall-Freigabe einrichten", "Can't connect? Allow through firewall");
    public static string Autostart => T("Mit Windows starten (unsichtbar im Infobereich)", "Start with Windows (hidden in the tray)");
    public static string VpnBannerTitle(string adapter) => T($"VPN aktiv ({adapter})", $"VPN active ({adapter})");
    public static string VpnBannerText => T(
        "Ein VPN blockiert oft Verbindungen aus dem eigenen WLAN. Zum Präsentieren das VPN trennen oder dort den Zugriff aufs lokale Netzwerk erlauben.",
        "A VPN often blocks connections from your own Wi-Fi. Disconnect it while presenting, or allow local network access in the VPN.");
    public static string LogVpnActive(string adapter) => T(
        $"VPN aktiv ({adapter}) – das Handy kommt evtl. nicht durch",
        $"VPN active ({adapter}) – your phone may not get through");
    public static string LogVpnGone => T("VPN getrennt", "VPN disconnected");
    public static string LogAttemptFailed(string ip) => T(
        $"Verbindungsversuch von {ip} abgebrochen",
        $"Connection attempt from {ip} aborted");
    public static string FirewallDone => T(
        "Erledigt – die Windows-Firewall lässt das Handy jetzt durch.",
        "Done – Windows Firewall now lets your phone connect.");
    public static string FirewallFailed(string detail) => T(
        $"Die Firewall-Freigabe hat nicht geklappt.\n\n{detail}",
        $"Could not allow PowerClick through the firewall.\n\n{detail}");
    public static string FirewallStillBlocked => T(
        "Die Freigabe ist eingerichtet, aber die Firewall blockiert weiterhin. Evtl. ist \"Alle eingehenden Verbindungen blockieren\" aktiv oder eine Firmenrichtlinie verhindert die Freigabe.",
        "The rule was added, but the firewall still blocks. \"Block all incoming connections\" may be on, or a company policy prevents it.");
    public static string FirewallBannerTitle => T("Die Firewall blockiert PowerClick", "Windows Firewall is blocking PowerClick");
    public static string FirewallBannerText => T("Das Handy kann sich so nicht verbinden.", "Your phone can't connect until it's allowed.");
    public static string FirewallFixButton => T("Jetzt freigeben", "Allow now");
    public static string LogFirewallBlocked => T("Firewall blockiert eingehende Verbindungen", "Firewall is blocking incoming connections");
    public static string LogFirewallOk => T("Firewall-Freigabe aktiv", "Firewall allows connections");
    public static string Activity => T("Verlauf", "Activity");
    public static string Open => T("Öffnen", "Open");
    public static string Exit => T("Beenden", "Exit");
    public static string TrayHint => T("PowerClick läuft im Hintergrund weiter.", "PowerClick keeps running in the background.");
    public static string AlreadyRunning => T("PowerClick läuft bereits (siehe Infobereich der Taskleiste).", "PowerClick is already running (see the system tray).");
    public static string PortInUse(int port) => T(
        $"Port {port} ist bereits belegt. Läuft PowerClick schon in einer anderen Sitzung?",
        $"Port {port} is already in use. Is PowerClick already running in another session?");

    public static string LogStarted(int port) => T($"Bereit (Port {port})", $"Ready (port {port})");
    public static string LogConnected(string device, string ip) => T($"{device} verbunden ({ip})", $"{device} connected ({ip})");
    public static string LogDisconnected(string device) => T($"{device} getrennt", $"{device} disconnected");
    public static string LogWrongPin(string ip) => T($"Falsche PIN von {ip}", $"Wrong PIN from {ip}");
    public static string LogBlocked(string ip) => T($"{ip} nach 5 falschen PINs für 5 Minuten gesperrt", $"{ip} blocked for 5 minutes after 5 wrong PINs");
    public static string LogPaired(string device) => T($"{device} neu gekoppelt", $"{device} paired");
    public static string LogUnknownDevice(string device, string ip) => T(
        $"{device} ({ip}) ist nicht mehr gekoppelt – PIN in der App neu eingeben",
        $"{device} ({ip}) is no longer paired – enter the PIN in the app again");
    public static string LogPairingLocked => T(
        "Viele falsche PINs – Koppeln neuer Handys für 10 Minuten gesperrt (gekoppelte Handys gehen weiter)",
        "Many wrong PINs – pairing new phones is locked for 10 minutes (paired phones still work)");
    public static string PairedCount(int n) => T(n == 1 ? "1 Handy" : $"{n} Handys", n == 1 ? "1 phone" : $"{n} phones");
    public static string Paired => T("Gekoppelt:", "Paired:");
    public static string ResetConfirm => T(
        "Neue PIN erzeugen und alle gekoppelten Handys entfernen?\n\nJedes Handy muss danach einmal die neue PIN eingeben. Sinnvoll, wenn jemand Unbefugtes die PIN gesehen hat.",
        "Generate a new PIN and remove all paired phones?\n\nEvery phone has to enter the new PIN once. Useful if someone unauthorized has seen the PIN.");
    public static string LogReset => T("Neue PIN – alle Handys entkoppelt", "New PIN – all phones unpaired");
    public static string LogDiscoveryUnavailable => T("Automatische Suche nicht verfügbar (UDP-Port belegt)", "Auto discovery unavailable (UDP port in use)");
    public static string LogCommand(string command, string device, string via) => $"{CommandName(command)} · {device} ({ViaName(via)})";

    private static string CommandName(string command) => command switch
    {
        "next" => T("Weiter", "Next"),
        "prev" => T("Zurück", "Previous"),
        "start" => T("Präsentation starten", "Start slide show"),
        "resume" => T("Ab aktueller Folie starten", "Start from current slide"),
        "end" => T("Präsentation beenden", "End slide show"),
        "black" => T("Schwarzer Bildschirm", "Black screen"),
        "white" => T("Weißer Bildschirm", "White screen"),
        _ => command,
    };

    private static string ViaName(string via) => via switch
    {
        "powerpoint" => "PowerPoint",
        "keyboard" => T("Tastatur", "keyboard"),
        "dry-run" => T("Testmodus", "test mode"),
        _ => via,
    };
}
