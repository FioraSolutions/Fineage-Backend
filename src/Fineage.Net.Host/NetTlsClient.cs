using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;

namespace Fineage.Net.Host;

/// <summary>Net TCP client TLS: mandatory SPKI pin set (primary + backup); no connect without pins.</summary>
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