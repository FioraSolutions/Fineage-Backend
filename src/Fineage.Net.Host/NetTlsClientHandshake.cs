using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;

namespace Fineage.Net.Host;

/// <summary>Client-side TLS for the Net TCP transport (same handshake order as production clients).</summary>
public static class NetTlsClientHandshake
{
    /// <summary>
    /// Performs the TLS handshake on an already-connected <paramref name="tcp"/> socket.
    /// When <paramref name="expectedServerCertificate"/> is set, the server leaf must match it (loopback tests).
    /// </summary>
    public static async Task<SslStream> AuthenticateAsync(
        TcpClient tcp,
        string targetHost,
        X509Certificate2? expectedServerCertificate,
        CancellationToken ct)
    {
        var ssl = new SslStream(tcp.GetStream(), leaveInnerStreamOpen: false);
        var options = new SslClientAuthenticationOptions
        {
            TargetHost = targetHost,
            EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
        };
        if (expectedServerCertificate != null)
        {
            byte[] expected = expectedServerCertificate.RawData;
            options.RemoteCertificateValidationCallback = (_, remote, _, _) =>
                remote is X509Certificate2 cert && cert.RawData.AsSpan().SequenceEqual(expected);
        }

        await ssl.AuthenticateAsClientAsync(options, ct).ConfigureAwait(false);
        return ssl;
    }
}