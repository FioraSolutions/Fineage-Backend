using System.Net;
using System.Net.Sockets;
using Fineage.Net.Contract;
using Fineage.Net.Host;
using Fineage.Testing;
using Xunit;

namespace Fineage.Net.Tests;

public sealed class TcpConnectionAdmissionTests
{
    [Fact]
    public async Task Third_connection_from_the_same_ip_is_rejected_while_two_are_held()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var server = CreateServer(maxPerIp: 2, maxPerSubnet: 64);
        int port = await StartEchoServerAsync(server, cts.Token);

        var clients = new List<TcpClient>();
        try
        {
            clients.Add(await ConnectHeldAsync(port, cts.Token));
            clients.Add(await ConnectHeldAsync(port, cts.Token));

            using var third = new TcpClient();
            await third.ConnectAsync(IPAddress.Loopback, port, cts.Token);
            int read = await third.GetStream().ReadAsync(new byte[1], cts.Token);
            Assert.Equal(0, read);
        }
        finally
        {
            foreach (TcpClient client in clients)
                client.Dispose();
            cts.Cancel();
        }
    }

    [Fact]
    public async Task Different_loopback_addresses_are_independent_under_per_ip_limits()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var server = CreateServer(maxPerIp: 1, maxPerSubnet: 64);
        int port = await StartEchoServerAsync(server, cts.Token);

        using var first = await ConnectBoundAsync(port, IPAddress.Loopback, cts.Token);
        using var second = await ConnectBoundAsync(port, IPAddress.Parse("127.0.0.2"), cts.Token);
        Assert.True(first.Connected);
        Assert.True(second.Connected);
        cts.Cancel();
    }

    [Fact]
    public async Task Subnet_limit_blocks_another_address_in_the_same_slash_24()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var server = CreateServer(maxPerIp: 8, maxPerSubnet: 1);
        int port = await StartEchoServerAsync(server, cts.Token);

        using var first = await ConnectBoundAsync(port, IPAddress.Parse("127.0.0.2"), cts.Token);
        using var second = new TcpClient();
        second.Client.Bind(new IPEndPoint(IPAddress.Parse("127.0.0.3"), 0));
        await second.ConnectAsync(IPAddress.Loopback, port, cts.Token);
        int read = await second.GetStream().ReadAsync(new byte[1], cts.Token);
        Assert.Equal(0, read);
        cts.Cancel();
    }

    [Fact]
    public void Ten_thousand_admit_and_dispose_cycles_leave_zero_limiter_keys()
    {
        TcpConnectionAdmissionSettings prod = TcpConnectionAdmissionSettings.ProductionListen;
        var settings = new TcpConnectionAdmissionSettings(
            maxConcurrentPerIp: 10_000,
            maxConcurrentPerSubnet: 10_000,
            keyStoreCapacity: 64,
            prod.PreAuthenticationDeadline,
            prod.PreAuthenticationMaxBytes,
            prod.PartialFrameAssemblyDeadline);
        var limiter = new BoundedKeyedLimiter(settings.KeyStoreCapacity);
        var admission = new TcpConnectionAdmission(limiter, settings);
        string ipKey = TcpPeerKeys.IpKey(new IPEndPoint(IPAddress.Loopback, 1));

        for (int i = 0; i < 10_000; i++)
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            using var connector = new TcpClient();
            connector.Connect(IPAddress.Loopback, port);
            using TcpClient accepted = listener.AcceptTcpClient();
            EndPoint remote = accepted.Client.RemoteEndPoint
                ?? throw new InvalidOperationException("test_accept_remote_endpoint_missing");
            TcpConnectionAdmissionLease? lease = admission.TryAdmit(accepted, "test", remote);
            Assert.NotNull(lease);
            lease!.Dispose();
        }

        Assert.Equal(0, limiter.KeyCount);
        Assert.NotNull(limiter.TryAcquire(ipKey, 1));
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

    static async Task<int> StartEchoServerAsync(NetTcpServer server, CancellationToken ct)
    {
        var ready = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = Task.Run(
            () => server.RunAsync(
                "127.0.0.1",
                0,
                async (conn, token) =>
                {
                    ready.TrySetResult(server.BoundPort);
                    try
                    {
                        await foreach (PacketEnvelope _ in conn.Inbox.ReadAllAsync(token))
                        {
                        }
                    }
                    catch (OperationCanceledException)
                    {
                    }
                },
                ct,
                maxConnections: 16,
                inboxCapacity: 8,
                outboundCapacity: NetConnection.DefaultOutboundCapacity),
            ct);

        for (int i = 0; i < 100; i++)
        {
            if (ready.Task.IsCompletedSuccessfully)
                return ready.Task.Result;
            if (server.BoundPort > 0)
                return server.BoundPort;
            await Task.Delay(20, ct);
        }

        throw new InvalidOperationException("test_server_did_not_bind");
    }

    static async Task<TcpClient> ConnectHeldAsync(int port, CancellationToken ct)
    {
        var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port, ct);
        Assert.True(client.Connected);
        return client;
    }

    static async Task<TcpClient> ConnectBoundAsync(int port, IPAddress localAddress, CancellationToken ct)
    {
        var client = new TcpClient();
        client.Client.Bind(new IPEndPoint(localAddress, 0));
        await client.ConnectAsync(IPAddress.Loopback, port, ct);
        return client;
    }
}