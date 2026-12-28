using Fineage.Game.Services;
using Fineage.Accounts;
using Fineage.Login;
using Fineage.Testing;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Interest;
using Fineage.Zone.Net;
using Fineage.Zone.Spawns;
using Fineage.Game.Economy;
using Fineage.Zone.World;
using Fineage.Zone.NpcHtml;
using Xunit;

using Fineage.Net.Host;

namespace Fineage.Zone.Tests;

/// <summary>
/// Net teleport feedback: a revive or gatekeeper relocation has to reach the moving client and
/// every peer that had it in view, or the client keeps rendering the old spot.
/// </summary>
[Trait("Category", "Integration")]
public sealed class NetTeleportFanoutTests
{
    [Fact]
    public async Task Revive_to_village_fans_one_teleport_to_the_nearest_town()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync();
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;

        int deathX = player.X, deathY = player.Y, deathZ = player.Z;
        Assert.Null(await kit.World.TryAdminKillPlayerAsync(session, CancellationToken.None));
        Assert.Null(await kit.World.TryReviveAsync(session, DeathProtocol.ReviveToVillage, CancellationToken.None));

        var frames = rec.Of(nameof(IWorldEventPublisher.FanoutTeleportToLocation));
        var only = Assert.Single(frames);
        Assert.Equal(player.ObjectId, (int)only[1]!);
        int x = (int)only[2]!, y = (int)only[3]!, z = (int)only[4]!;
        Assert.Equal(0, (int)only[5]!);
        Assert.Contains(player.ObjectId, Assert.IsAssignableFrom<IReadOnlyList<int>>(only[0]));

        // Mobius teleToLocation(TOWN): a RespawnZone race point wins over the death cell's map region.
        var regions = MapRegionCatalog.LoadDefault();
        var rules = kit.World.ZoneRules.Query(deathX, deathY, deathZ, player.Race);
        var region = !string.IsNullOrEmpty(rules.RespawnPoint)
            ? regions.ByName(rules.RespawnPoint)
            : regions.At(deathX, deathY);
        Assert.NotNull(region);
        Assert.Equal("Mothertree_Glade", region!.Name);
        Assert.Contains(region.RespawnPoints, pt =>
            !pt.IsChaotic && pt.Kind == "normal" && pt.X == x && pt.Y == y && pt.Z == z);
        Assert.NotEqual(TalkingIslandRestart.X, x);
    }

    [Fact]
    public async Task Gatekeeper_bypass_takes_the_fee_and_fans_the_jump_to_the_owner()
    {
        var (world, session) = await GatekeeperWorldAsync();
        var (bridge, rec) = NetBridgeRecorder.Create();
        world.NetBridge = bridge;

        int marker = session.ObjectId;
        // The gatekeeper's first page links Chat 1, whose list page carries the teleport link (#1271).
        Assert.Null(await world.TryNpcTalkAsync(session, GateObjectId, CancellationToken.None));
        // Load-test gatekeeper bots send the verb with NpcObjectId on the packet (Mobius client form).
        Assert.Null(await world.TryBypassAsync(session, GateObjectId, "Chat 1", CancellationToken.None));
        Assert.Null(await world.TryBypassAsync(session, GateObjectId, "teleport NORMAL 0", CancellationToken.None));

        var frames = rec.Of(nameof(IWorldEventPublisher.FanoutTeleportToLocation));
        var only = Assert.Single(frames);
        Assert.Equal(marker, (int)only[1]!);
        Assert.Equal(100, (int)only[2]!);
        Assert.Equal(0, (int)only[3]!);
        Assert.Contains(marker, Assert.IsAssignableFrom<IReadOnlyList<int>>(only[0]));
    }

    [Fact]
    public async Task Gatekeeper_jump_tells_the_client_who_left_and_who_appeared()
    {
        var (world, session) = await GatekeeperWorldAsync(destinationX: 7_000);
        // Enter does not always link the gate. A step while the bridge is still off fills the knownlist;
        // the jump must then tell the client that the gate left view.
        Assert.Null(await world.TryMoveAsync(session, 50, 0, 0, CancellationToken.None));
        var (bridge, rec) = NetBridgeRecorder.Create();
        world.NetBridge = bridge;

        Assert.Null(await world.TryNpcTalkAsync(session, GateObjectId, CancellationToken.None));
        Assert.Null(await world.TryBypassAsync(session, 0, $"npc_{GateObjectId}_Chat 1", CancellationToken.None));
        Assert.Null(await world.TryBypassAsync(session, 0, $"npc_{GateObjectId}_teleport NORMAL 0", CancellationToken.None));

        var frames = rec.Of(nameof(IWorldEventPublisher.FanoutKnownlistDiff));
        var diff = Assert.Single(frames);
        Assert.Equal(session.ObjectId, (int)diff[0]!);
        Assert.Contains(GateObjectId, Assert.IsAssignableFrom<IReadOnlyList<int>>(diff[2]));
    }

    const int GateObjectId = 61000;

    static Task<(ZoneWorld World, ZoneSession Session)> GatekeeperWorldAsync() =>
        GatekeeperWorldAsync(destinationX: 100);

    static async Task<(ZoneWorld World, ZoneSession Session)> GatekeeperWorldAsync(int destinationX)
    {
        var store = MemoryAccountStore.InMemory();
        string zoneId = ZoneHandoffTestKit.AllocateZoneId();
        var map = new SpawnMapDefinition(
            SpawnCatalog.DefaultMapId,
            true,
            [new SpawnNpcDefinition(GateObjectId, 30006, "Roxxy", 0, 0, 0, 0, false, 100, 80f, 40f, 60, 0, "Gatekeeper", "Teleporter",
                 Lethalable: true)]);
        var world = TestZoneWorld.Own(new ZoneWorld(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            expertisePenalty: true,
            trainerSpLearn: true,
            aoi: new GridAoi(),
            spawnCatalog: SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition> { [SpawnCatalog.DefaultMapId] = map }),
            accounts: store,
            teleports: FreeTeleports(destinationX),
            teleportOffset: 0,
            ledgerJournal: new MemoryLedgerJournal(),
            html: NpcHtmlCatalog.LoadDefault()
, adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));
        world.SessionOwner = zoneId;
        var login = new LoginService(store, ZoneHandoffTestKit.HandoffStore(store, world), WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(TimeProvider.System));
        var ticket = login.Play("gate", "secretsecret1", "Rook", HumanClasses.Fighter);
        Assert.True(ticket.Ok && ticket.Value != null);
        Assert.True(store.TryReplaceItems(ticket.Value.Account, ticket.Value.CharacterId, default, [new StoredItem(57, 50_000, -1)]));
        Assert.True(AccountSessionLeaseTestKit.SavePresence(
            store, ticket.Value.Account, ticket.Value.CharacterId, 0, 0, 0, null, zoneId));

        var session = new ZoneSession();
        ZoneHandoffTestKit.BindSessionFromHandoff(session, store, world.SessionOwner, ticket.Value, DateTimeOffset.UtcNow, world);
        Assert.True(await world.TryEnterAsync(session, CancellationToken.None));
        return (world, session);
    }

    static TeleportCatalog FreeTeleports(int destinationX) => TeleportCatalog.Parse(
        """
        {
          "gatekeepers": [
            {
              "npcId": 30006,
              "lists": [
                {
                  "name": "NORMAL",
                  "type": "NORMAL",
                  "locations": [
                    { "id": 0, "name": "Near", "x": DEST_X, "y": 0, "z": 0, "feeCount": 0 }
                  ]
                }
              ]
            }
          ]
        }
        """.Replace("DEST_X", destinationX.ToString()),
        "test");
}
