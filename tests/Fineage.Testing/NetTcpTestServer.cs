using System.Net.Security;
using System.Net.Sockets;
using Fineage.Net.Host;

namespace Fineage.Testing;

/// <summary>Loopback <see cref="NetTcpServer"/> with production admission settings and TLS material.</summary>
public static class NetTcpTestServer
{
    public static readonly TimeSpan DefaultTestHandshakeDeadline = TimeSpan.FromMilliseconds(5000);

    public static NetTcpServer Create(string endpoint = "test", TimeSpan? handshakeDeadline = null) =>
        Create(TimeProvider.System, TcpConnectionAdmissionSettings.HighConnectionFanout, endpoint, handshakeDeadline);

    public static NetTcpServer Create(
        TimeProvider time,
        TcpConnectionAdmissionSettings admissionSettings,
        string endpoint = "test",
        TimeSpan? handshakeDeadline = null) =>
        new(
            time,
            admissionSettings,
            NetTcpTlsTestBootstrap.SharedServerCredentials,
            handshakeDeadline ?? DefaultTestHandshakeDeadline)
        {
            Endpoint = endpoint,
        };

    public static async Task<SslStream> ConnectTlsAsync(TcpClient tcp, CancellationToken ct) =>
        await NetTlsClient.ConnectAsync(
            tcp,
            targetHost: "localhost",
            NetTlsSpkiPins.LoadFromConfigured(),
            ct).ConfigureAwait(false);
}