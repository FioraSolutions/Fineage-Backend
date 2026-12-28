using System.Reflection;
using Fineage.Accounts;
using Fineage.Testing;
using Fineage.Login;
using Fineage.Zone.Net;
using Fineage.Zone.Spawns;
using Fineage.Game.Economy;
using Fineage.Zone.World;
using Xunit;

using Fineage.Net.Host;

namespace Fineage.Zone.Tests;

/// <summary>Mobius aggressive scan (aggroRange), AggroList hate, clan help and Net attack stance.</summary>
public sealed class ZoneAggroTests
{
    public class StanceRecorder : DispatchProxy
    {
        public readonly List<(int ObjectId, bool InStance)> Stances = [];
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method?.Name == nameof(IWorldEventPublisher.FanoutAttackStance))
                Stances.Add(((int)args![1]!, (bool)args[3]!));
            return method?.ReturnType == typeof(bool) ? false : null;
        }
    }

    [Fact]
    public void Damage_hate_follows_mobius_addDamageHate()
    {
        Assert.Equal(100 * 100 / 17, ZoneWorld.DamageHate(100, 10));
        Assert.Equal(1, ZoneWorld.DamageHate(0, 80));
    }

    [Fact]
    public async Task Aggressive_mob_attacks_in_range_calls_clan_and_sends_stance()
    {
        using var _zone = ZoneHandoffTestKit.PinZoneId(out string zoneId);
        var store = MemoryAccountStore.InMemory();
        var login = new LoginService(store, new ZoneTicketStore(store, zoneId), WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(TimeProvider.System));
        Assert.True(login.Register("aggro", "passpass1234").Ok);
        var created = login.CreateHuman("aggro", "Bait", HumanClasses.Fighter);
        Assert.True(created.Ok);

        async Task<(ZoneWorld, ZoneEntity)> Enter(SpawnCatalog spawns)
        {
            var ticket = login.Play("aggro", "passpass1234", created.Value!.Name, HumanClasses.Fighter);
            var world = TestZoneWorld.Own(new ZoneWorld(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            expertisePenalty: true,
            trainerSpLearn: true,
            accounts: store,
            spawnCatalog: spawns,
            activeMapId: "aggro",
            ledgerJournal: new MemoryLedgerJournal()
, adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));
            var session = new ZoneSession();
            world.SessionOwner = zoneId;
            ZoneHandoffTestKit.BindSessionFromHandoff(session, store, zoneId, ticket.Value!, DateTimeOffset.UtcNow, world);
            Assert.True(await world.TryEnterAsync(session, CancellationToken.None));
            Assert.True(world.TryGetLivePlayer(session, out var player));
            return (world, player);
        }

        static SpawnCatalog Map(params SpawnNpcDefinition[] npcs) =>
            SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition> { ["aggro"] = new("aggro", true, npcs) });

        var (_, probe) = await Enter(Map());
        int x = probe.X, y = probe.Y, z = probe.Z;
        SpawnNpcDefinition Mob(int id, int dx, bool aggressive, string clan) =>
            new(id, 90000 + id, "Mob" + id, x + dx, y, z, 0, true, 500, 80f, 40f, 60, 0, "", "Monster", Level: 5,
                AttackRange: 40, AttackSpeed: 253, Aggressive: aggressive, AggroRange: 400, ClanHelpRange: 300,
                Clans: [clan], Lethalable: true);

        var (world, player) = await Enter(Map(
            Mob(9_100_001, 200, aggressive: true, "WOLF"),
            Mob(9_100_002, 450, aggressive: false, "WOLF"),   // 250 from the caller: clan help
            Mob(9_100_003, 480, aggressive: false, "ORC"),    // other clan: stays idle
            Mob(9_100_004, 2000, aggressive: true, "WOLF")));  // outside aggroRange
        var bridge = DispatchProxy.Create<IWorldEventPublisher, StanceRecorder>();
        world.NetBridge = bridge;
        // Mobius _globalAggro = -10 blocks proactive aggro for 10s. This test is the scan itself.
        foreach (int id in new[] { 9_100_001, 9_100_002, 9_100_003, 9_100_004 })
        {
            if (world.TryGetEntityById(id, out var mob))
            {
                mob.ProactiveAggroAtMs = 0;
                mob.GlobalAggro = 0;
            }
        }

        await world.RunCombatTickAsync(CancellationToken.None);

        int Target(int id) => world.TryGetEntityById(id, out var e) ? e.AggroTargetId : -1;
        Assert.Equal(player.ObjectId, Target(9_100_001));
        Assert.Equal(player.ObjectId, Target(9_100_002));
        Assert.Equal(0, Target(9_100_003));
        Assert.Equal(0, Target(9_100_004));
        Assert.True(world.TryGetEntityById(9_100_001, out var caller));
        Assert.True(caller.HateList[player.ObjectId] >= 1);
        var stances = ((StanceRecorder)(object)bridge).Stances;
        Assert.Contains((9_100_001, true), stances);
        // Aggro-range and clan-help enter attack intention the same way a hit does: they run.
        Assert.True(caller.Running);
        Assert.True(world.TryGetEntityById(9_100_002, out var helper) && helper.Running);
        Assert.True(world.TryGetEntityById(9_100_003, out var otherClan) && !otherClan.Running);
        Assert.True(world.TryGetEntityById(9_100_004, out var tooFar) && !tooFar.Running);
    }

    [Fact]
    public async Task Fresh_aggressive_mob_does_not_aggro_for_ten_seconds()
    {
        using var _zone = ZoneHandoffTestKit.PinZoneId(out string zoneId);
        var store = MemoryAccountStore.InMemory();
        var login = new LoginService(store, new ZoneTicketStore(store, zoneId), WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(TimeProvider.System));
        Assert.True(login.Register("fresh", "passpass1234").Ok);
        var created = login.CreateHuman("fresh", "Fresh", HumanClasses.Fighter);
        Assert.True(created.Ok);
        static SpawnCatalog Map(params SpawnNpcDefinition[] npcs) =>
            SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition> { ["fresh"] = new("fresh", true, npcs) });

        var ticket = login.Play("fresh", "passpass1234", created.Value!.Name, HumanClasses.Fighter);
        var probeWorld = TestZoneWorld.Own(new ZoneWorld(
        loadTestCombat: LoadTestCombatSettings.Disabled,
        expertisePenalty: true,
        trainerSpLearn: true,
        accounts: store,
        spawnCatalog: Map(),
        activeMapId: "fresh",
        ledgerJournal: new MemoryLedgerJournal()
, adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));
        probeWorld.SessionOwner = zoneId;
        var session = new ZoneSession();
        ZoneHandoffTestKit.BindSessionFromHandoff(session, store, zoneId, ticket.Value!, DateTimeOffset.UtcNow, probeWorld);
        Assert.True(await probeWorld.TryEnterAsync(session, CancellationToken.None));
        Assert.True(probeWorld.TryGetLivePlayer(session, out var player));
        int px = player.X, py = player.Y, pz = player.Z;
        await probeWorld.LeaveAsync(session, CancellationToken.None);

        var mob = new SpawnNpcDefinition(
            9_100_010, 20001, "Gremlin", px + 50, py, pz, 0,
            true, 80, 80f, 40f, 30, 0, NpcType: "Monster", Level: 1, Aggressive: true, AggroRange: 400);
        var catalog = Map(mob);
        var ticket2 = login.Play("fresh", "passpass1234", created.Value.Name, HumanClasses.Fighter);
        var world2 = TestZoneWorld.Own(new ZoneWorld(
        loadTestCombat: LoadTestCombatSettings.Disabled,
        expertisePenalty: true,
        trainerSpLearn: true,
        accounts: store,
        spawnCatalog: catalog,
        activeMapId: "fresh",
        ledgerJournal: new MemoryLedgerJournal()
, adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));
        world2.SessionOwner = zoneId;
        var session2 = new ZoneSession();
        ZoneHandoffTestKit.BindSessionFromHandoff(session2, store, zoneId, ticket2.Value!, DateTimeOffset.UtcNow, world2);
        Assert.True(await world2.TryEnterAsync(session2, CancellationToken.None));
        await world2.RunCombatTickAsync(CancellationToken.None);
        Assert.True(world2.TryGetEntityById(9_100_010, out var spawned));
        Assert.Equal(0, spawned.AggroTargetId);
        Assert.False(spawned.Running);
    }
}
