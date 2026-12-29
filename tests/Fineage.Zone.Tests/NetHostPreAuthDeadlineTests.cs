using System.Net;
using System.Net.Sockets;
using Fineage.Accounts;
using Fineage.Net.Contract;
using Fineage.Net.Host;
using Fineage.Testing;
using Fineage.Zone.Net;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class NetHostPreAuthDeadlineTests
{
    [Fact]
    public async Task Zone_net_host_closes_silent_socket_at_pre_auth_deadline()
    {
        var clock = new FakeTimeProvider();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        TcpConnectionAdmissionSettings settings = TcpConnectionAdmissionSettings.ProductionListen;
        var server = NetTcpTestServer.Create(clock, settings, endpoint: "zone");
        var zone = CreateZoneHandler(clock, cts.Token);
        int port = await StartZoneAsync(server, zone, clock, cts.Token);

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port, cts.Token);
        await using var stream = await NetTcpTestServer.ConnectTlsAsync(client, cts.Token);
        await Task.Delay(50, cts.Token);
        Task<int> read = stream.ReadAsync(new byte[1], cts.Token).AsTask();
        clock.Advance(settings.PreAuthenticationDeadline + TimeSpan.FromSeconds(1));
        int bytes = await read;
        Assert.Equal(0, bytes);
    }

    [Fact]
    public async Task Zone_health_probe_stays_on_pre_auth_deadline_after_hello_and_ping()
    {
        var clock = new FakeTimeProvider();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        TcpConnectionAdmissionSettings settings = TcpConnectionAdmissionSettings.ProductionListen;
        var server = NetTcpTestServer.Create(clock, settings, endpoint: "zone");
        int port = await StartZoneAsync(server, CreateZoneHandler(clock, cts.Token), clock, cts.Token);

        uint probeFlags =
            ProtocolCapabilities.FeatureSession
            | ProtocolCapabilities.FeatureWorldPresence
            | ProtocolCapabilities.FeaturePing
            | ProtocolCapabilities.FeatureZoneHealthProbe;

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port, cts.Token);
        await using var stream = await NetTcpTestServer.ConnectTlsAsync(client, cts.Token);

        await NetFraming.WriteAsync(
            stream,
            new PacketEnvelope
            {
                Opcode = NetOpcode.Hello,
                RequestSequence = 1,
                Payload = NetCodec.EncodeHello(new HelloMsg { ClientName = "health-probe", FeatureFlags = probeFlags }),
            },
            cts.Token);
        PacketEnvelope? helloAck = await NetFraming.ReadAsync(stream, cts.Token);
        Assert.NotNull(helloAck);
        Assert.Equal(NetOpcode.HelloAck, helloAck.Opcode);

        await NetFraming.WriteAsync(
            stream,
            new PacketEnvelope
            {
                Opcode = NetOpcode.Ping,
                RequestSequence = 2,
                Payload = NetCodec.EncodePing(new PingMsg { Nonce = 1, ClientTimestamp = 0 }),
            },
            cts.Token);
        PacketEnvelope? pong = await NetFraming.ReadAsync(stream, cts.Token);
        Assert.NotNull(pong);
        Assert.Equal(NetOpcode.Pong, pong.Opcode);

        await Task.Delay(50, cts.Token);
        Task<int> read = stream.ReadAsync(new byte[1], cts.Token).AsTask();
        clock.Advance(settings.PreAuthenticationDeadline + TimeSpan.FromSeconds(1));
        int bytes = await read;
        Assert.Equal(0, bytes);
    }

    static NetZoneServer CreateZoneHandler(FakeTimeProvider clock, CancellationToken simulationCt)
    {
        var store = MemoryAccountStore.InMemory();
        var world = TestZoneWorld.Own(new ZoneWorld(
            LoadTestCombatSettings.Disabled,
            expertisePenalty: true,
            trainerSpLearn: true,
            accounts: store,
            ledgerJournal: new Fineage.Game.Economy.MemoryLedgerJournal(),
            adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));
        string zoneId = ZoneHandoffTestKit.AllocateZoneId();
        world.SessionOwner = zoneId;
        var handoff = ZoneHandoffTestKit.HandoffStore(store, world);
        world.StartSimulation(simulationCt);
        var lobby = ZoneCharacterLobby.Create(world, store, handoff, clock);
        return new NetZoneServer(
            handoff,
            world,
            clock,
            new AuthThrottlePolicy(AuthThrottleSettings.Standard, clock),
            store,
            lobby);
    }

    static async Task<int> StartZoneAsync(
        NetTcpServer server,
        NetZoneServer zone,
        FakeTimeProvider clock,
        CancellationToken ct)
    {
        _ = Task.Run(
            () => server.RunAsync(
                "127.0.0.1",
                0,
                zone.HandleAsync,
                ct,
                maxConnections: 4,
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

        throw new InvalidOperationException("zone net server did not bind");
    }
}