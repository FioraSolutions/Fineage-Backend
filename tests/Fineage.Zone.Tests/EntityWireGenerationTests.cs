using Fineage.Accounts;
using Fineage.Game;
using Fineage.Login;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Testing;
using Fineage.Zone;
using Fineage.Zone.Combat;
using Fineage.Zone.Net;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>CL-4 / P1-7: single zone-scoped generation registry and wire encoding.</summary>
public sealed class EntityWireGenerationTests
{
    [Fact]
    public async Task Mob_respawn_bumps_wire_generation_on_same_object_id()
    {
        using var _zone = ZoneHandoffTestKit.PinZoneId(out string zoneId);
        var gremlin = TalkingIsland.Gremlins[0];
        var row = new SpawnNpcDefinition(
            gremlin.ObjectId,
            gremlin.NpcId,
            gremlin.Name,
            gremlin.X,
            gremlin.Y,
            gremlin.Z,
            gremlin.Heading,
            gremlin.Attackable,
            TalkingIsland.GremlinMaxHp,
            gremlin.RunSpeed,
            gremlin.WalkSpeed,
            RespawnDelaySeconds: 0,
            RespawnRandomSeconds: 0,
            Title: gremlin.Title ?? "",
            NpcType: string.IsNullOrEmpty(gremlin.NpcType) ? "Monster" : gremlin.NpcType,
            Lethalable: true);

        var catalog = SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            [SpawnCatalog.DefaultMapId] = new(SpawnCatalog.DefaultMapId, Enabled: true, [row])
        });

        var clock = new SteppedClock(DateTimeOffset.UtcNow);
        var world = ZoneHandoffTestKit.OwnForZone(
            zoneId,
            new ZoneWorld(
                loadTestCombat: LoadTestCombatSettings.Disabled,
                expertisePenalty: true,
                trainerSpLearn: true,
                spawnCatalog: catalog,
                clock: () => clock.Now,
                spawnRandom: new Random(0),
                adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));

        var store = MemoryAccountStore.InMemory();
        var login = new LoginService(
            store,
            new ZoneTicketStore(store, zoneId),
            WorldStatePunishments.Gate(store),
            LoginServiceDependencies.Create(TimeProvider.System));
        var ticket = login.Play("spawn", "secretsecret1", "Hero", HumanClasses.Fighter).Value!;
        var session = new ZoneSession();
        ZoneHandoffTestKit.BindSessionFromHandoff(session, store, zoneId, ticket, DateTimeOffset.UtcNow, world);
        Assert.True(await world.TryEnterAsync(session, CancellationToken.None));

        Assert.True(world.TryGetEntityById(gremlin.ObjectId, out var live));
        Assert.Equal(1u, live.WireGeneration);

        Assert.Null(await world.TryMoveAsync(session, gremlin.X, gremlin.Y, gremlin.Z, CancellationToken.None));
        Assert.Null(await world.TrySelectTargetAsync(session, gremlin.ObjectId, CancellationToken.None));
        for (int hit = 0; hit < TalkingIsland.GremlinMaxHp; hit++)
        {
            if (await world.TryAttackAsync(session, gremlin.ObjectId, CancellationToken.None) != null)
                break;
            clock.Advance(TimeSpan.FromMilliseconds(ZoneCombat.PlayerMeleeHitDelayMs));
            await world.RunCombatTickAsync(CancellationToken.None);
            clock.Advance(TimeSpan.FromMilliseconds(ZoneCombat.AutoAttackIntervalMs - ZoneCombat.PlayerMeleeHitDelayMs));
            await world.RunCombatTickAsync(CancellationToken.None);
        }

        clock.Advance(TimeSpan.FromMilliseconds(ZoneCombat.CorpseDecayMs));
        world.AdvanceSpawnSystem();
        clock.Advance(TimeSpan.FromSeconds(1));
        world.AdvanceSpawnSystem();

        Assert.True(world.TryGetEntityById(gremlin.ObjectId, out var respawned));
        Assert.Equal(2u, respawned.WireGeneration);
        Assert.Equal(2u, ((EntityIdMap)world.EntityWireGenerations!).ToEntityId(gremlin.ObjectId).Generation);
    }

    [Fact]
    public async Task Player_relog_bumps_auth_generation_before_enter_bind()
    {
        using var bench = new WorldBench(LoadTestCombatSettings.Disabled);
        var player = await bench.EnterAsync();
        uint first = player.Player.WireGeneration;
        await bench.World.LeaveAsync(player.Session, CancellationToken.None);

        var relog = ZoneHandoffTestKit.NewRelogSession(player, bench.Now());
        Assert.True(await bench.World.TryEnterAsync(relog, CancellationToken.None));
        Assert.True(bench.World.TryGetLivePlayer(relog, out var entity));
        Assert.Equal(first + 1, entity.WireGeneration);
    }

    [Fact]
    public async Task Attack_fanout_uses_distinct_attacker_and_target_generations()
    {
        using var bench = new WorldBench(LoadTestCombatSettings.Disabled);
        var attacker = await bench.EnterAsync(clearRecorder: false);
        _ = await bench.EnterAsync(x: attacker.Player.X + 40, clearRecorder: false);

        var mob = bench.World.SpawnMonsterAt(20001, attacker.Player.X + 20, attacker.Player.Y, attacker.Player.Z);
        uint mobGen = mob.WireGeneration;

        _ = await bench.World.TrySelectTargetAsync(attacker.Session, mob.ObjectId, CancellationToken.None);
        _ = await bench.World.TryAttackAsync(attacker.Session, mob.ObjectId, CancellationToken.None);

        var attack = bench.Rec.Of(nameof(IWorldEventPublisher.FanoutAttackState))
            .Select(a => a[1])
            .OfType<AttackMsg>()
            .LastOrDefault();
        Assert.NotNull(attack);
        Assert.Equal(attacker.Player.WireGeneration, attack.AttackerWireGeneration);
        Assert.Equal(mobGen, attack.TargetWireGeneration);
    }

    [Fact]
    public async Task Knownlist_enter_encodes_live_entity_generation_not_placeholder()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, self) = await kit.EnterAsync();
        var (_, other) = await kit.EnterAsync(x: NetTestKit.ElfX + 120);

        var map = (EntityIdMap)kit.World.EntityWireGenerations!;
        var fanout = new NetKnownlistFanout(kit.World, map, new NetPresenceHub(), _ => 300, _ => 0);
        var frames = fanout.EncodeKnownlistDiffNetFrames(
            session.ObjectId,
            [other.ObjectId],
            []);

        var spawn = frames.Single(f => f.Opcode == NetOpcode.EntitySpawn && f.PeerObjectId == 0);
        var msg = NetCodec.DecodeEntitySpawn(spawn.Payload);
        Assert.Equal(other.WireGeneration, msg.EntityGeneration);
        Assert.NotEqual(0u, msg.EntityGeneration);
        kit.Dispose();
    }

    sealed class SteppedClock(DateTimeOffset start)
    {
        public DateTimeOffset Now { get; private set; } = start;

        public void Advance(TimeSpan delta) => Now += delta;
    }
}