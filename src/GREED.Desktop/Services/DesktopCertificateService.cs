using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace GREED.Desktop.Services;

/// <summary>Owns a long-lived, user-scoped GREED TLS identity in the Windows Current User certificate store.</summary>
public sealed class DesktopCertificateService
{
    private const string Subject = "CN=GREED Desktop Pairing";

    public X509Certificate2 GetOrCreate()
    {
        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadWrite);
        var existing = store.Certificates.Cast<X509Certificate2>()
            .Where(c => c.Subject == Subject && c.HasPrivateKey && c.NotAfter > DateTime.UtcNow.AddDays(1))
            .OrderByDescending(c => c.NotAfter).FirstOrDefault();
        if (existing is not null) return new X509Certificate2(existing);

        var key = CngKey.Create(CngAlgorithm.ECDsaP256, "GREED-Desktop-Pairing-v1",
            new CngKeyCreationParameters
            {
                Provider = CngProvider.MicrosoftSoftwareKeyStorageProvider,
                KeyCreationOptions = CngKeyCreationOptions.OverwriteExistingKey,
                ExportPolicy = CngExportPolicies.None
            });
        using var ecdsa = new ECDsaCng(key);
        var request = new CertificateRequest(Subject, ecdsa, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
        using var created = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddYears(5));
        store.Add(created);
        return new X509Certificate2(store.Certificates.Cast<X509Certificate2>().First(c => c.Thumbprint == created.Thumbprint));
    }

    public static string Sha256Fingerprint(X509Certificate2 certificate) =>
        Convert.ToHexString(SHA256.HashData(certificate.RawData));
}
