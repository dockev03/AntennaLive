using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace AntennaLive.Remote;

/// <summary>Certificat auto-signé du studio (ADR-76). La tablette le signale : on compare l'empreinte affichée au studio.</summary>
public static class RemoteCertificate
{
    /// <summary>Au-delà de 825 jours, les appareils Apple refusent un certificat, même accepté à la main.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(820);
    private static readonly TimeSpan RenewBefore = TimeSpan.FromDays(30);

    /// <summary>Nouveau certificat au format PKCS#12, clé privée comprise : à chiffrer avant de l'enregistrer.</summary>
    public static byte[] Create(string hostName, IEnumerable<IPAddress> addresses, DateTimeOffset now)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=AntennaLive", key, HashAlgorithmName.SHA256);
        var names = new SubjectAlternativeNameBuilder();
        if (Uri.CheckHostName(hostName) == UriHostNameType.Dns && hostName.All(char.IsAscii))
            names.AddDnsName(hostName);
        names.AddDnsName("localhost");
        foreach (var address in addresses)
            names.AddIpAddress(address);
        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
        using var certificate = request.CreateSelfSigned(now.AddDays(-1), now + Lifetime);
        return certificate.Export(X509ContentType.Pkcs12);
    }

    // SChannel (Windows) refuse une clé purement en mémoire : options par défaut, la clé temporaire part avec Dispose.
    public static X509Certificate2 Load(byte[] pkcs12) => X509CertificateLoader.LoadPkcs12(pkcs12, null);

    public static bool NeedsRenewal(X509Certificate2 certificate, DateTimeOffset now) =>
        !certificate.HasPrivateKey || certificate.NotAfter.ToUniversalTime() - RenewBefore <= now.UtcDateTime ||
        certificate.NotBefore.ToUniversalTime() > now.UtcDateTime;

    /// <summary>Empreinte SHA-256 par paires, comme l'affichent les navigateurs.</summary>
    public static string Fingerprint(X509Certificate2 certificate) =>
        string.Join(':', certificate.GetCertHash(HashAlgorithmName.SHA256).Select(b => b.ToString("X2")));
}
