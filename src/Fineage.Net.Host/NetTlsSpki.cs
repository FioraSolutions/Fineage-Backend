using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Fineage.Net.Host;

/// <summary>SHA-256 SPKI pinning helpers (Unity client uses the same pin format).</summary>
public static class NetTlsSpki
{
    public static string ComputeSha256Pin(X509Certificate2 certificate)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        byte[] spki = certificate.PublicKey.ExportSubjectPublicKeyInfo();
        return Convert.ToBase64String(SHA256.HashData(spki));
    }
}