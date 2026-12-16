using System.Net;
using System.Net.Sockets;
using System.Text;
using Fineage.Net.Contract;
using Fineage.Net.Host;
using Fineage.Net.Tests.Testing;
using Fineage.Login;
using Fineage.Login.Net;
using Fineage.Accounts;
using Xunit;

namespace Fineage.Net.Tests;

public sealed class TcpPreAuthenticationTests
{
    [Fact]
    public async Task Silent_connection_without_hello_closes_at_the_pre_auth_deadline()
    {
        var clock = new FakeTimeProvider();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var server = new NetTcpServer(clock, TcpConnectionAdmissionSettings.ProductionListen) { Endpoint = "login" };
        int port = await StartLoginAsync(server, clock, cts.Token);

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port, cts.Token);
        NetworkStream stream = client.GetStream();
        await Task.Delay(50, cts.Token);
        var read = stream.ReadAsync(new byte[1], cts.Token).AsTask();

        clock.Advance(TcpConnectionAdmissionSettings.ProductionListen.PreAuthenticationDeadline + TimeSpan.FromSeconds(1));
        int bytes = await read;
        Assert.Equal(0, bytes);
    }

    [Fact]
    public async Task Incomplete_frame_closes_at_partial_assembly_deadline()
    {
        var clock = new FakeTimeProvider();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var server = new NetTcpServer(clock, TcpConnectionAdmissionSettings.ProductionListen) { Endpoint = "login" };
        int port = await StartLoginAsync(server, clock, cts.Token);

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port, cts.Token);
        NetworkStream stream = client.GetStream();
        byte[] prefix = NetFraming.Encode(new PacketEnvelope
        {
            Opcode = NetOpcode.Hello,
            RequestSequence = 1,
            Payload = Encoding.UTF8.GetBytes("x")
        }).AsSpan(0, 6).ToArray();
        await stream.WriteAsync(prefix, cts.Token);
        await Task.Delay(50, cts.Token);

        var read = stream.ReadAsync(new byte[1], cts.Token).AsTask();
        clock.Advance(TcpConnectionAdmissionSettings.ProductionListen.PartialFrameAssemblyDeadline + TimeSpan.FromSeconds(1));
        int bytes = await read;
        Assert.Equal(0, bytes);
    }

    [Fact]
    public async Task After_transport_authentication_idle_replaces_pre_auth_deadline()
    {
        var clock = new FakeTimeProvider();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var server = new NetTcpServer(clock, TcpConnectionAdmissionSettings.ProductionListen) { Endpoint = "login" };
        int port = await StartLoginAsync(server, clock, cts.Token, idleSeconds: 2);

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port, cts.Token);
        NetworkStream stream = client.GetStream();
        await NetFraming.WriteAsync(stream, new PacketEnvelope
        {
            Opcode = NetOpcode.Hello,
            RequestSequence = 1,
            Payload = NetCodec.EncodeHello(new HelloMsg { ClientName = "t", FeatureFlags = ProtocolCapabilities.FeatureSession })
        }, cts.Token);
        _ = await NetFraming.ReadAsync(stream, cts.Token);

        await NetFraming.WriteAsync(stream, new PacketEnvelope
        {
            Opcode = NetOpcode.Auth,
            RequestSequence = 2,
            Payload = NetCodec.EncodeAuth(new AuthMsg { Account = "alice", Password = "secret", RegisterIfMissing = false })
        }, cts.Token);
        _ = await NetFraming.ReadAsync(stream, cts.Token);

        clock.Advance(TcpConnectionAdmissionSettings.ProductionListen.PreAuthenticationDeadline + TimeSpan.FromSeconds(1));
        Assert.True(client.Connected);

        var idleRead = stream.ReadAsync(new byte[1], cts.Token).AsTask();
        clock.Advance(TimeSpan.FromSeconds(3));
        int eof = await idleRead;
        Assert.Equal(0, eof);
    }

    static async Task<int> StartLoginAsync(
        NetTcpServer server,
        FakeTimeProvider clock,
        CancellationToken ct,
        int idleSeconds = 1800)
    {
        var service = new LoginService(MemoryAccountStore.InMemory(), new HandoffTokens(HandoffTokens.DefaultSecret));
        Assert.True(service.Register("alice", "secret").Ok);
        var lobby = new NetLoginServer(
            service,
            maxMessagesPerSecond: 120,
            idleTimeout: TimeSpan.FromSeconds(idleSeconds));
        var ready = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = Task.Run(
            () => server.RunAsync(
                "127.0.0.1",
                0,
                lobby.HandleAsync,
                ct,
                maxConnections: 8,
                inboxCapacity: 32,
                outboundCapacity: NetConnection.DefaultOutboundCapacity),
            ct);

        for (int i = 0; i < 150; i++)
        {
            clock.Advance(TimeSpan.FromMilliseconds(1));
            if (server.BoundPort > 0)
                return server.BoundPort;
            await Task.Delay(10, ct);
        }

        throw new InvalidOperationException("login_test_server_did_not_bind");
    }
}