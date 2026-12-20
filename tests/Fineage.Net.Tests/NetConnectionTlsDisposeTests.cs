using System.Net.Sockets;
using Fineage.Net.Host;
using Fineage.Testing;
using Xunit;

namespace Fineage.Net.Tests;

[Collection(nameof(TcpTlsBehaviorCollection))]
public sealed class NetConnectionTlsDisposeTests
{
    [Fact]
    public async Task DisposeAsync_closes_authenticated_SslStream_without_handshake_failure_metric()
    {
        const string endpoint = "ssl-dispose";
        using var metrics = new TlsHandshakeFailedMetricListener(endpoint);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var handlerDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var server = NetTcpTestServer.Create(endpoint);
        var host = Task.Run(
            () => server.RunAsync(
                "127.0.0.1",
                0,
                async (conn, handlerCt) =>
                {
                    await using (conn.ConfigureAwait(false))
                    {
                        await Task.Delay(200, handlerCt);
                    }

                    handlerDone.SetResult();
                },
                cts.Token,
                maxConnections: 4,
                inboxCapacity: 32,
                outboundCapacity: NetConnection.DefaultOutboundCapacity),
            cts.Token);

        int port = await WaitForPortAsync(server, cts.Token);
        using var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", port, cts.Token);
        await using var ssl = await NetTcpTestServer.ConnectTlsAsync(client, cts.Token);
        await handlerDone.Task.WaitAsync(cts.Token);

        cts.Cancel();
        try { await host; } catch (OperationCanceledException) { /* expected */ }

        Assert.Equal(0, metrics.CountForEndpoint());
        await Assert.ThrowsAnyAsync<Exception>(async () =>
            await ssl.ReadExactlyAsync(new byte[1], cts.Token));
    }

    static async Task<int> WaitForPortAsync(NetTcpServer server, CancellationToken ct)
    {
        int port = 0;
        for (int i = 0; i < 100 && port == 0; i++)
        {
            await Task.Delay(20, ct);
            port = server.BoundPort;
        }

        Assert.True(port > 0);
        return port;
    }
}