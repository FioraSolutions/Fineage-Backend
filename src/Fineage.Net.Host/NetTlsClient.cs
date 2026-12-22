using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;

namespace Fineage.Net.Host;

/// <summary>
/// Net TCP client TLS: **pin-only trust** — the validation callback accepts the server leaf only when its
/// SHA-256 SPKI pin is in the configured set (primary + backup). Chain building, hostname, and CA trust are
/// not used; self-signed server certificates are expected. Rotate by publishing a backup pin before reissue.
/// </summary>
public static class NetTlsClient
{
    public static async Task<SslStream> ConnectAsync(
        TcpClient tcp,
        string targetHost,
        NetTlsSpkiPins pins,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(tcp);
        ArgumentNullException.ThrowIfNull(pins);
        if (string.IsNullOrWhiteSpace(targetHost))
            throw new ArgumentException("Target host is required.", nameof(targetHost));

        var ssl = new SslStream(tcp.GetStream(), leaveInnerStreamOpen: false);
        var options = new SslClientAuthenticationOptions
        {
            TargetHost = targetHost,
            EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
            RemoteCertificateValidationCallback = (_, remote, _, _) =>
                remote is X509Certificate2 leaf && pins.Matches(leaf),
        };

        await ssl.AuthenticateAsClientAsync(options, ct).ConfigureAwait(false);
        return ssl;
    }
}