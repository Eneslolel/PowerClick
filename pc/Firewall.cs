namespace PowerClick;

internal enum FirewallStatus
{
    /// <summary>Eingehende Verbindungen zu PowerClick sind erlaubt (oder die Firewall ist aus).</summary>
    Ok,

    /// <summary>Es gibt Blockier-Regeln – z. B. weil bei der Windows-Abfrage "Abbrechen" gedrückt wurde.</summary>
    Blocked,

    /// <summary>Keine Freigabe für das aktuelle Netzwerkprofil (z. B. nur "Privat" erlaubt, WLAN ist "Öffentlich").</summary>
    NotAllowed,

    /// <summary>Konnte nicht geprüft werden.</summary>
    Unknown,
}

/// <summary>
/// Prüft und repariert die Windows-Firewall-Freigabe direkt über die Firewall-COM-Schnittstelle
/// (HNetCfg.FwPolicy2) – ohne netsh/PowerShell, die auf manchen PCs nicht im Suchpfad liegen.
/// Lesen geht ohne Adminrechte, Ändern nur im erhöhten Prozess ("PowerClick.exe --firewall").
/// </summary>
internal static class Firewall
{
    public const string ElevatedArgument = "--firewall";

    private const string RuleName = "PowerClick";
    private const int DirectionIn = 1;
    private const int ActionBlock = 0;
    private const int ActionAllow = 1;
    private const int ProtocolTcp = 6;
    private const int ProtocolAny = 256;
    private const int AllProfiles = 0x7FFFFFFF;
    private static readonly int[] ProfileTypes = [1, 2, 4]; // Domäne, Privat, Öffentlich

    public static FirewallStatus Check()
    {
        string? exe = Environment.ProcessPath;
        if (exe == null) return FirewallStatus.Unknown;
        try
        {
            dynamic policy = CreatePolicy();
            int current = policy.CurrentProfileTypes;
            var activeProfiles = ProfileTypes
                .Where(p => (current & p) != 0 && (bool)policy.FirewallEnabled[p])
                .ToList();
            if (activeProfiles.Count == 0) return FirewallStatus.Ok; // Firewall aus

            if (activeProfiles.Any(p => (bool)policy.BlockAllInboundTraffic[p])) return FirewallStatus.Blocked;

            var allowed = new HashSet<int>();
            bool blocked = false;
            foreach (dynamic rule in policy.Rules)
            {
                if ((int)rule.Direction != DirectionIn || !(bool)rule.Enabled) continue;
                if (!SamePath((string?)rule.ApplicationName, exe)) continue;
                int protocol = rule.Protocol;
                if (protocol != ProtocolTcp && protocol != ProtocolAny && (int)rule.Action == ActionAllow) continue;
                int profiles = rule.Profiles;
                foreach (int p in activeProfiles)
                {
                    if ((profiles & p) == 0) continue;
                    if ((int)rule.Action == ActionBlock) blocked = true;
                    else allowed.Add(p);
                }
            }

            if (blocked) return FirewallStatus.Blocked;
            return activeProfiles.All(allowed.Contains) ? FirewallStatus.Ok : FirewallStatus.NotAllowed;
        }
        catch (Exception)
        {
            return FirewallStatus.Unknown;
        }
    }

    /// <summary>
    /// Läuft im erhöhten Prozess: entfernt alle Regeln für diese EXE (auch Blockier-Regeln) und
    /// legt eine Freigabe für alle Netzwerkprofile an.
    /// </summary>
    /// <returns>Exit-Code: 0 = ok, 1 = Fehler, 2 = Regel angelegt, aber weiterhin blockiert.</returns>
    public static int Apply(string? resultFile)
    {
        try
        {
            string exe = Environment.ProcessPath ?? throw new InvalidOperationException("Programmpfad unbekannt");
            dynamic policy = CreatePolicy();

            var oldRules = new List<dynamic>();
            foreach (dynamic rule in policy.Rules)
            {
                if (SamePath((string?)rule.ApplicationName, exe)) oldRules.Add(rule);
            }
            foreach (dynamic rule in oldRules)
            {
                // Eindeutig umbenennen und dann löschen – Remove() arbeitet über den Namen,
                // und Windows nennt seine Regeln einfach "powerclick.exe".
                string temporaryName = "PowerClick-remove-" + Guid.NewGuid().ToString("N");
                rule.Name = temporaryName;
                policy.Rules.Remove(temporaryName);
            }

            dynamic newRule = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FWRule", throwOnError: true)!)!;
            newRule.Name = RuleName;
            newRule.Description = "Erlaubt der PowerClick-Handy-App, sich mit diesem PC zu verbinden.";
            newRule.ApplicationName = exe;
            newRule.Protocol = ProtocolAny;
            newRule.Direction = DirectionIn;
            newRule.Action = ActionAllow;
            newRule.Profiles = AllProfiles;
            // Nur Geräte im selben Netz – nie aus dem Internet, auch wenn der PC eine öffentliche IP hat.
            newRule.RemoteAddresses = "LocalSubnet";
            newRule.Enabled = true;
            policy.Rules.Add(newRule);

            FirewallStatus status = Check();
            WriteResult(resultFile, $"{oldRules.Count} alte Regel(n) entfernt, Freigabe angelegt. Status: {status}");
            return status == FirewallStatus.Ok ? 0 : 2;
        }
        catch (Exception ex)
        {
            WriteResult(resultFile, ex.GetType().Name + ": " + ex.Message);
            return 1;
        }
    }

    private static dynamic CreatePolicy() =>
        Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2", throwOnError: true)!)!;

    private static bool SamePath(string? rulePath, string exe)
    {
        if (string.IsNullOrWhiteSpace(rulePath)) return false;
        try
        {
            string expanded = Environment.ExpandEnvironmentVariables(rulePath);
            return string.Equals(Path.GetFullPath(expanded), Path.GetFullPath(exe), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Der erhöhte Prozess schreibt nur in eine Datei mit erwartetem Namen im Temp-Ordner –
    /// sonst könnte ein Aufrufer ihn als "Schreib-irgendwohin-mit-Adminrechten" missbrauchen.
    /// </summary>
    public static bool IsValidResultFile(string? file)
    {
        if (string.IsNullOrEmpty(file)) return false;
        try
        {
            string full = Path.GetFullPath(file);
            string temp = Path.GetFullPath(Path.GetTempPath());
            string name = Path.GetFileName(full);
            return string.Equals(Path.GetDirectoryName(full)?.TrimEnd('\\') + "\\", temp.TrimEnd('\\') + "\\",
                       StringComparison.OrdinalIgnoreCase) &&
                   name.StartsWith("powerclick-firewall-", StringComparison.OrdinalIgnoreCase) &&
                   name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) &&
                   !File.Exists(full);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static void WriteResult(string? file, string text)
    {
        if (!IsValidResultFile(file)) return;
        try { File.WriteAllText(file!, text); } catch (Exception) { /* nur Diagnose */ }
    }
}
