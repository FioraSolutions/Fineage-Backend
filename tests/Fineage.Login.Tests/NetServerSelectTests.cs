using Fineage.Accounts;
using Fineage.Game.Punishment;
using Fineage.Login.Net;
using Fineage.Net.Contract;
using Xunit;

namespace Fineage.Login.Tests;

public sealed class NetServerSelectTests
{
    sealed class FakeZoneStatus(bool reachable, int players) : IZoneStatusSource
    {
        public Task<ZoneStatusReading> ReadAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new ZoneStatusReading(reachable, players));
    }

    static NetLoginServer CreateServer(MemoryAccountStore store, IZoneStatusSource? zoneStatus = null)
    {
        var handoff = ZoneTicketStore.ForEnvironment(store);
        var service = new LoginService(
            store,
            handoff,
            WorldStatePunishments.Gate(store),
            LoginServiceDependencies.Create(TimeProvider.System));
        var catalog = new GameServerCatalog(
            [new GameServerDefinition(1, "Test World", "normal", "127.0.0.1", 9777)],
            maxPlayers: 100);
        return new NetLoginServer(service, TimeProvider.System, catalog: catalog, zoneStatus: zoneStatus ?? new FakeZoneStatus(true, 10));
    }

    [Fact]
    public async Task Zero_feature_flags_hello_auth_and_lists_characters_without_server_select()
    {
        var store = MemoryAccountStore.InMemory();
        var server = CreateServer(store);
        var handoff = ZoneTicketStore.ForEnvironment(store);
        var service = new LoginService(
            store,
            handoff,
            WorldStatePunishments.Gate(store),
            LoginServiceDependencies.Create(TimeProvider.System));
        Assert.True(service.Register("zero", "secretsecret1").Ok);

        await using var link = await NetLink.OpenAsync(server);
        await link.SendAsync(
            NetOpcode.Hello,
            NetCodec.EncodeHello(new HelloMsg { Major = 1, Minor = 0, ClientName = "tests", FeatureFlags = 0 }));
        PacketEnvelope ack = await link.ReadAsync();
        Assert.Equal(NetOpcode.HelloAck, ack.Opcode);
        uint ackFlags = NetCodec.DecodeHelloAck(ack.Payload).FeatureFlags;
        Assert.True((ackFlags & ProtocolCapabilities.FeatureServerSelect) == 0);

        await AuthAsync(link, "zero", "secretsecret1");

        await link.SendAsync(NetOpcode.ListCharacters, NetCodec.EncodeListCharacters(new ListCharactersMsg()));
        Assert.Equal(NetOpcode.CharacterRoster, (await link.ReadAsync()).Opcode);
    }

    [Fact]
    public async Task Legacy_client_lists_characters_without_server_select()
    {
        var store = MemoryAccountStore.InMemory();
        var server = CreateServer(store);
        var handoff = ZoneTicketStore.ForEnvironment(store);
        var service = new LoginService(
            store,
            handoff,
            WorldStatePunishments.Gate(store),
            LoginServiceDependencies.Create(TimeProvider.System));
        Assert.True(service.Register("legacy", "secretsecret1").Ok);

        await using var link = await NetLink.OpenAsync(server);
        await link.AutoAuthAsync("legacy", "secretsecret1");

        await link.SendAsync(NetOpcode.ListCharacters, NetCodec.EncodeListCharacters(new ListCharactersMsg()));
        Assert.Equal(NetOpcode.CharacterRoster, (await link.ReadAsync()).Opcode);
    }

    [Fact]
    public async Task Server_list_round_trip_and_last_server_id_persist()
    {
        var store = MemoryAccountStore.InMemory();
        var server = CreateServer(store, new FakeZoneStatus(true, 90));
        var handoff = ZoneTicketStore.ForEnvironment(store);
        var service = new LoginService(
            store,
            handoff,
            WorldStatePunishments.Gate(store),
            LoginServiceDependencies.Create(TimeProvider.System));
        Assert.True(service.Register("picker", "secretsecret1").Ok);

        await using var link = await NetLink.OpenAsync(server);
        await HelloAsync(link, withServerSelect: true);
        await AuthAsync(link, "picker", "secretsecret1");

        await link.SendAsync(NetOpcode.ListServers, NetCodec.EncodeListServers(new ListServersMsg()));
        ServerListMsg list = NetCodec.DecodeServerList((await link.ReadAsync()).Payload);
        Assert.Equal(0, list.LastServerId);
        Assert.Single(list.Servers);
        Assert.Equal("online", list.Servers[0].Status);
        Assert.Equal("busy", list.Servers[0].Traffic);

        await link.SendAsync(NetOpcode.SelectServer, NetCodec.EncodeSelectServer(new SelectServerMsg { ServerId = 1 }));
        Assert.True(NetCodec.DecodeSelectServerResult((await link.ReadAsync()).Payload).Ok);
        Assert.Equal(1, store.GetLastServerId("picker"));

        await link.SendAsync(NetOpcode.ListServers, NetCodec.EncodeListServers(new ListServersMsg()));
        list = NetCodec.DecodeServerList((await link.ReadAsync()).Payload);
        Assert.Equal(1, list.LastServerId);
    }

    [Fact]
    public async Task Without_zone_probe_status_is_unknown_not_faked_online()
    {
        var store = MemoryAccountStore.InMemory();
        var server = CreateServer(store, UnavailableZoneStatus.Instance);
        var handoff = ZoneTicketStore.ForEnvironment(store);
        var service = new LoginService(
            store,
            handoff,
            WorldStatePunishments.Gate(store),
            LoginServiceDependencies.Create(TimeProvider.System));
        Assert.True(service.Register("nostatus", "secretsecret1").Ok);

        await using var link = await NetLink.OpenAsync(server);
        await HelloAsync(link, withServerSelect: true);
        await AuthAsync(link, "nostatus", "secretsecret1");

        await link.SendAsync(NetOpcode.ListServers, NetCodec.EncodeListServers(new ListServersMsg()));
        ServerListMsg list = NetCodec.DecodeServerList((await link.ReadAsync()).Payload);
        Assert.Equal("unknown", list.Servers[0].Status);
        Assert.Equal("unknown", list.Servers[0].Traffic);
    }

    [Fact]
    public async Task Server_select_client_must_pick_server_before_roster()
    {
        var store = MemoryAccountStore.InMemory();
        var server = CreateServer(store);
        var handoff = ZoneTicketStore.ForEnvironment(store);
        var service = new LoginService(
            store,
            handoff,
            WorldStatePunishments.Gate(store),
            LoginServiceDependencies.Create(TimeProvider.System));
        Assert.True(service.Register("blocked", "secretsecret1").Ok);

        await using var link = await NetLink.OpenAsync(server);
        await HelloAsync(link, withServerSelect: true);
        await AuthAsync(link, "blocked", "secretsecret1");

        await link.SendAsync(NetOpcode.ListCharacters, NetCodec.EncodeListCharacters(new ListCharactersMsg()));
        PacketEnvelope reply = await link.ReadAsync();
        Assert.Equal(NetOpcode.Reject, reply.Opcode);
        Assert.Equal("server_required", NetCodec.DecodeReject(reply.Payload).Code);
    }

    [Fact]
    public void Server_list_codec_roundtrip()
    {
        var msg = new ServerListMsg
        {
            LastServerId = 3,
            Servers =
            [
                new GameServerEntryNet
                {
                    ServerId = 1,
                    Name = "Fineage",
                    Host = "127.0.0.1",
                    Port = 9777,
                    Status = "online",
                    Traffic = "normal",
                    Type = "normal"
                }
            ]
        };
        ServerListMsg back = NetCodec.DecodeServerList(NetCodec.EncodeServerList(msg));
        Assert.Equal(msg.LastServerId, back.LastServerId);
        Assert.Equal(msg.Servers[0].Name, back.Servers[0].Name);
        Assert.Equal(msg.Servers[0].Status, back.Servers[0].Status);
    }

    static async Task HelloAsync(NetLink link, bool withServerSelect)
    {
        uint flags = ProtocolCapabilities.FeatureSession | ProtocolCapabilities.FeatureLobby;
        if (withServerSelect)
            flags |= ProtocolCapabilities.FeatureServerSelect;
        await link.SendAsync(
            NetOpcode.Hello,
            NetCodec.EncodeHello(new HelloMsg { Major = 1, Minor = 0, ClientName = "tests", FeatureFlags = flags }));
        PacketEnvelope ack = await link.ReadAsync();
        Assert.Equal(NetOpcode.HelloAck, ack.Opcode);
        uint ackFlags = NetCodec.DecodeHelloAck(ack.Payload).FeatureFlags;
        if (withServerSelect)
            Assert.True((ackFlags & ProtocolCapabilities.FeatureServerSelect) != 0);
        else
            Assert.True((ackFlags & ProtocolCapabilities.FeatureServerSelect) == 0);
    }

    static async Task AuthAsync(NetLink link, string account, string password)
    {
        await link.SendAsync(NetOpcode.Auth, NetCodec.EncodeAuth(new AuthMsg { Account = account, Password = password }));
        PacketEnvelope reply = await link.ReadAsync();
        Assert.Equal(NetOpcode.AuthResult, reply.Opcode);
        Assert.True(NetCodec.DecodeAuthResult(reply.Payload).Ok);
    }
}