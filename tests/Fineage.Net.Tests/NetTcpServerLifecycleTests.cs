using System.Net;
using System.Net.Sockets;
using Fineage.Net.Host;
using Fineage.Testing;
using Xunit;

namespace Fineage.Net.Tests;

public sealed class NetTcpServerLifecycleTests
{
    [Fact]
    public async Task Handler_operation_canceled_while_session_active_logs_handler_failure()
    {
        TextWriter previousError = Console.Error;
        using var log = new StringWriter();
        Console.SetError(log);
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var server = NetTcpTestServer.Create(
                TimeProvider.System,
                TcpConnectionAdmissionSettings.ProductionListen,
                endpoint: "lifecycle");
            _ = Task.Run(
                () => server.RunAsync(
                    "127.0.0.1",
                    0,
                    static (_, _) => throw new OperationCanceledException("handler_abort_without_cancel"),
                    cts.Token,
                    maxConnections: 4,
                    inboxCapacity: 8,
                    outboundCapacity: NetConnection.DefaultOutboundCapacity),
                cts.Token);

            int port = await WaitForBindAsync(server, cts.Token);
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, port, cts.Token);
            await using var tlsStream = await NetTcpTestServer.ConnectTlsAsync(client, cts.Token);
            await Task.Delay(300, cts.Token);

            string stderr = log.ToString();
            Assert.Contains("connection_handler_failed", stderr, StringComparison.Ordinal);
            Assert.Contains("OperationCanceledException", stderr, StringComparison.Ordinal);
        }
        finally
        {
            Console.SetError(previousError);
        }
    }

    [Fact]
    public async Task Stopping_listener_waits_for_live_connections_without_object_disposed_on_slots()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var server = NetTcpTestServer.Create(
            TimeProvider.System,
            TcpConnectionAdmissionSettings.ProductionListen,
            endpoint: "lifecycle");
        var sessionStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task serverRun = Task.Run(
            () => server.RunAsync(
                "127.0.0.1",
                0,
                async (_, token) =>
                {
                    sessionStarted.TrySetResult();
                    await Task.Delay(Timeout.Infinite, token);
                },
                cts.Token,
                maxConnections: 4,
                inboxCapacity: 8,
                outboundCapacity: NetConnection.DefaultOutboundCapacity),
            cts.Token);

        int port = await WaitForBindAsync(server, cts.Token);
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port, cts.Token);
        await using var tls = await NetTcpTestServer.ConnectTlsAsync(client, cts.Token);
        await sessionStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), cts.Token);

        cts.Cancel();
        await serverRun.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None);
        int eof = await tls.ReadAsync(new byte[1], CancellationToken.None);
        Assert.Equal(0, eof);
    }

    [Fact]
    public async Task Admission_rejects_do_not_leak_connection_slots()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var server = CreateServer(maxPerIp: 1, maxPerSubnet: 64);
        _ = Task.Run(
            () => server.RunAsync(
                "127.0.0.1",
                0,
                HoldInboxAsync,
                cts.Token,
                maxConnections: 2,
                inboxCapacity: 8,
                outboundCapacity: NetConnection.DefaultOutboundCapacity),
            cts.Token);
        int port = await WaitForBindAsync(server, cts.Token);

        using var held = await ConnectAsync(port, cts.Token);

        for (int i = 0; i < 3; i++)
        {
            using var rejected = await ConnectAsync(port, cts.Token);
            int read = await rejected.GetStream().ReadAsync(new byte[1], cts.Token);
            Assert.Equal(0, read);
        }

        held.Dispose();
        await Task.Delay(50, cts.Token);
        using var admitted = await ConnectAsync(port, cts.Token);
        Assert.True(admitted.Connected);
        cts.Cancel();
    }

    static async Task HoldInboxAsync(NetConnection conn, CancellationToken token)
    {
        try
        {
            await foreach (var _ in conn.Inbox.ReadAllAsync(token))
            {
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    static async Task<int> WaitForBindAsync(NetTcpServer server, CancellationToken ct)
    {
        for (int i = 0; i < 100; i++)
        {
            if (server.BoundPort > 0)
                return server.BoundPort;
            await Task.Delay(20, ct);
        }

        throw new InvalidOperationException("test_server_did_not_bind");
    }

    static NetTcpServer CreateServer(int maxPerIp, int maxPerSubnet)
    {
        TcpConnectionAdmissionSettings prod = TcpConnectionAdmissionSettings.ProductionListen;
        var settings = new TcpConnectionAdmissionSettings(
            maxPerIp,
            maxPerSubnet,
            keyStoreCapacity: 256,
            prod.PreAuthenticationDeadline,
            prod.PreAuthenticationMaxBytes,
            prod.PartialFrameAssemblyDeadline);
        return NetTcpTestServer.Create(TimeProvider.System, settings, endpoint: "test");
    }

    static async Task<TcpClient> ConnectAsync(int port, CancellationToken ct)
    {
        var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port, ct);
        return client;
    }
}