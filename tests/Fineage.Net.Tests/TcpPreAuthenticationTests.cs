using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using Fineage.Net.Contract;
using Fineage.Net.Host;
using Fineage.Testing;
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
        var server = NetTcpTestServer.Create(
            clock,
            TcpConnectionAdmissionSettings.ProductionListen,
            endpoint: "login");
        int port = await StartLoginAsync(server, clock, cts.Token);

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port, cts.Token);
        await using SslStream stream = await NetTcpTestServer.ConnectTlsAsync(client, cts.Token);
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
        var server = NetTcpTestServer.Create(
            clock,
            TcpConnectionAdmissionSettings.ProductionListen,
            endpoint: "login");
        int port = await StartLoginAsync(server, clock, cts.Token);

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port, cts.Token);
        await using SslStream stream = await NetTcpTestServer.ConnectTlsAsync(client, cts.Token);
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
    public async Task Trailing_bytes_after_complete_frame_closes_at_partial_deadline_before_auth()
    {
        await Trailing_bytes_after_complete_frame_closes_at_partial_deadline(authenticate: false);
    }

    [Fact]
    public async Task Trailing_bytes_after_complete_frame_closes_at_partial_deadline_after_auth()
    {
        await Trailing_bytes_after_complete_frame_closes_at_partial_deadline(authenticate: true);
    }

    async Task Trailing_bytes_after_complete_frame_closes_at_partial_deadline(bool authenticate)
    {
        var clock = new FakeTimeProvider();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var server = NetTcpTestServer.Create(
            clock,
            TcpConnectionAdmissionSettings.ProductionListen,
            endpoint: "login");
        int port = await StartLoginAsync(server, clock, cts.Token);

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port, cts.Token);
        await using SslStream stream = await NetTcpTestServer.ConnectTlsAsync(client, cts.Token);

        byte[] helloFrame = NetFraming.Encode(new PacketEnvelope
        {
            Opcode = NetOpcode.Hello,
            RequestSequence = 1,
            Payload = NetCodec.EncodeHello(new HelloMsg { ClientName = "t", FeatureFlags = ProtocolCapabilities.FeatureSession })
        });
        byte[] trailingPrefix = NetFraming.Encode(new PacketEnvelope
        {
            Opcode = authenticate ? NetOpcode.ListCharacters : NetOpcode.Auth,
            RequestSequence = authenticate ? 3u : 2u,
            Payload = authenticate ? Array.Empty<byte>() : NetCodec.EncodeAuth(new AuthMsg { Account = "alice", Password = "secretsecret1", RegisterIfMissing = false })
        }).AsSpan(0, 4).ToArray();

        if (authenticate)
        {
            await stream.WriteAsync(helloFrame, cts.Token);
            _ = await NetFraming.ReadAsync(stream, cts.Token);
            await NetFraming.WriteAsync(stream, new PacketEnvelope
            {
                Opcode = NetOpcode.Auth,
                RequestSequence = 2,
                Payload = NetCodec.EncodeAuth(new AuthMsg { Account = "alice", Password = "secretsecret1", RegisterIfMissing = false })
            }, cts.Token);
            _ = await NetFraming.ReadAsync(stream, cts.Token);
            byte[] listFrame = NetFraming.Encode(new PacketEnvelope
            {
                Opcode = NetOpcode.ListCharacters,
                RequestSequence = 3,
                Payload = Array.Empty<byte>()
            });
            byte[] afterAuthCombined = new byte[listFrame.Length + trailingPrefix.Length];
            listFrame.CopyTo(afterAuthCombined, 0);
            trailingPrefix.CopyTo(afterAuthCombined, listFrame.Length);
            await stream.WriteAsync(afterAuthCombined, cts.Token);
        }
        else
        {
            byte[] combined = new byte[helloFrame.Length + trailingPrefix.Length];
            helloFrame.CopyTo(combined, 0);
            trailingPrefix.CopyTo(combined, helloFrame.Length);
            await stream.WriteAsync(combined, cts.Token);
            _ = await NetFraming.ReadAsync(stream, cts.Token);
        }
        await Task.Delay(50, cts.Token);

        clock.Advance(TcpConnectionAdmissionSettings.ProductionListen.PartialFrameAssemblyDeadline + TimeSpan.FromSeconds(1));
        await Task.Delay(50, cts.Token);
        int bytesRead;
        do
        {
            bytesRead = await stream.ReadAsync(new byte[256], cts.Token);
        }
        while (bytesRead > 0);

        Assert.Equal(0, bytesRead);
    }

    [Fact]
    public async Task After_transport_authentication_idle_replaces_pre_auth_deadline()
    {
        var clock = new FakeTimeProvider();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var server = NetTcpTestServer.Create(
            clock,
            TcpConnectionAdmissionSettings.ProductionListen,
            endpoint: "login");
        int port = await StartLoginAsync(server, clock, cts.Token, idleSeconds: 120);

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port, cts.Token);
        await using SslStream stream = await NetTcpTestServer.ConnectTlsAsync(client, cts.Token);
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
            Payload = NetCodec.EncodeAuth(new AuthMsg { Account = "alice", Password = "secretsecret1", RegisterIfMissing = false })
        }, cts.Token);
        _ = await NetFraming.ReadAsync(stream, cts.Token);

        clock.Advance(TcpConnectionAdmissionSettings.ProductionListen.PreAuthenticationDeadline + TimeSpan.FromSeconds(1));

        await NetFraming.WriteAsync(stream, new PacketEnvelope
        {
            Opcode = NetOpcode.ListCharacters,
            RequestSequence = 3,
            Payload = Array.Empty<byte>()
        }, cts.Token);
        PacketEnvelope roster = await NetFraming.ReadAsync(stream, cts.Token);
        Assert.Equal(NetOpcode.CharacterRoster, roster.Opcode);

        Task<int> idleRead = stream.ReadAsync(new byte[1], cts.Token).AsTask();
        clock.Advance(TimeSpan.FromSeconds(121));
        int eof = await idleRead;
        Assert.Equal(0, eof);
    }

    static async Task<int> StartLoginAsync(
        NetTcpServer server,
        FakeTimeProvider clock,
        CancellationToken ct,
        int idleSeconds = 1800)
    {
        var store = MemoryAccountStore.InMemory();
        var service = new LoginService(
            store,
            new ZoneTicketStore(store, ZoneIdentity.Resolve()),
            WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(TimeProvider.System));
        Assert.True(service.Register("alice", "secretsecret1").Ok);
        var lobby = new NetLoginServer(
            service,
            clock,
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