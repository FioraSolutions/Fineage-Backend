namespace Fineage.Net.Host;

/// <summary>Filesystem paths for the mandatory Net TCP server TLS certificate and private key.</summary>
public static class NetTcpTlsSettings
{
    public const string CertPathVariable = "FINEAGE_NET_TLS_CERT_PATH";
    public const string KeyPathVariable = "FINEAGE_NET_TLS_KEY_PATH";

    public static string RequireCertificatePath()
    {
        string? path = Environment.GetEnvironmentVariable(CertPathVariable);
        if (string.IsNullOrWhiteSpace(path))
            throw new InvalidOperationException($"{CertPathVariable} is not set; Net TCP TLS requires a certificate file path.");
        return path.Trim();
    }

    public static string RequirePrivateKeyPath()
    {
        string? path = Environment.GetEnvironmentVariable(KeyPathVariable);
        if (string.IsNullOrWhiteSpace(path))
            throw new InvalidOperationException($"{KeyPathVariable} is not set; Net TCP TLS requires a private key file path.");
        return path.Trim();
    }
}