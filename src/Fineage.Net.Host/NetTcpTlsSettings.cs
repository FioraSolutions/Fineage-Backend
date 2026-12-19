namespace Fineage.Net.Host;

/// <summary>Filesystem paths for the mandatory Net TCP server TLS certificate and private key.</summary>
public static class NetTcpTlsSettings
{
    public const string CertPathVariable = "FINEAGE_NET_TLS_CERT_PATH";
    public const string KeyPathVariable = "FINEAGE_NET_TLS_KEY_PATH";
    public const string HandshakeDeadlineVariable = "FINEAGE_NET_TLS_HANDSHAKE_DEADLINE_MS";
    public const string SpiPinsVariable = "FINEAGE_NET_TLS_SPKI_PINS";

    public static readonly TimeSpan MaxHandshakeDeadline = TimeSpan.FromMilliseconds(30_000);

    public static TimeSpan RequireHandshakeDeadline()
    {
        string? text = Environment.GetEnvironmentVariable(HandshakeDeadlineVariable);
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new InvalidOperationException(
                $"{HandshakeDeadlineVariable} is not set; Net TCP TLS requires a server handshake deadline in milliseconds.");
        }

        if (!int.TryParse(text, out int milliseconds) || milliseconds < 1 || milliseconds > (int)MaxHandshakeDeadline.TotalMilliseconds)
        {
            throw new InvalidOperationException(
                $"{HandshakeDeadlineVariable}='{text}' is not an integer in the range 1..{(int)MaxHandshakeDeadline.TotalMilliseconds} (milliseconds).");
        }

        return TimeSpan.FromMilliseconds(milliseconds);
    }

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