using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace PowerClick;

/// <summary>
/// Dauerhafte TLS-Identität des PCs: ein ECDSA-P-256-Schlüssel im Windows-Schlüsselspeicher des
/// Benutzers (nicht exportierbar, keine Datei). Daraus wird bei jedem Start ein selbstsigniertes
/// Zertifikat erzeugt. Das Handy merkt sich beim Koppeln den Fingerabdruck des öffentlichen
/// Schlüssels (SHA-256 über SubjectPublicKeyInfo) und erkennt so später jeden fremden "PC".
/// </summary>
internal sealed class TlsIdentity
{
    private const string DefaultKeyName = "PowerClick Receiver Key";

    private TlsIdentity(X509Certificate2 certificate, string fingerprint)
    {
        Certificate = certificate;
        Fingerprint = fingerprint;
    }

    public X509Certificate2 Certificate { get; }

    /// <summary>SHA-256 über den öffentlichen Schlüssel, 64 Hex-Zeichen (klein).</summary>
    public string Fingerprint { get; }

    /// <summary>Kurze Kennung für die Suche im Netz (erste 128 Bit des Fingerabdrucks).</summary>
    public string Id => Fingerprint[..32];

    public static TlsIdentity LoadOrCreate()
    {
        // Nur für Tests: eigener Schlüsselname, damit Tests die echte Identität nicht anfassen.
        string keyName = Environment.GetEnvironmentVariable("POWERCLICK_KEYNAME") is { Length: > 0 } custom
            ? custom
            : DefaultKeyName;

        CngProvider provider = CngProvider.MicrosoftSoftwareKeyStorageProvider;
        CngKey key = CngKey.Exists(keyName, provider)
            ? CngKey.Open(keyName, provider)
            : CngKey.Create(CngAlgorithm.ECDsaP256, keyName, new CngKeyCreationParameters
            {
                Provider = provider,
                ExportPolicy = CngExportPolicies.None,
                KeyUsage = CngKeyUsages.Signing,
            });

        using var ecdsa = new ECDsaCng(key);
        var request = new CertificateRequest("CN=PowerClick", ecdsa, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, critical: true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            [new Oid("1.3.6.1.5.5.7.3.1")], critical: false)); // Server-Authentifizierung
        X509Certificate2 certificate = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1),
            DateTimeOffset.UtcNow.AddYears(10));

        byte[] spki = certificate.PublicKey.ExportSubjectPublicKeyInfo();
        string fingerprint = Convert.ToHexStringLower(SHA256.HashData(spki));
        return new TlsIdentity(certificate, fingerprint);
    }
}
