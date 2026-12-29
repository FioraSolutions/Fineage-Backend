using Fineage.Accounts;
using Fineage.Game;
using Fineage.Login;
using Fineage.Net.Contract;
using Fineage.Net.Host;
using Fineage.Protocol;
using Fineage.Testing;
using Fineage.Zone;
using Fineage.Zone.Combat;
using Fineage.Zone.Net;
using Fineage.Zone.MonsterRace;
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
        for (int swing = 0; swing < row.MaxHp * 4; swing++)
        {
            if (!world.TryGetEntityById(gremlin.ObjectId, out live) || live.Dead || live.CurHp <= 0)
                break;
            if (await world.TryAttackAsync(session, gremlin.ObjectId, CancellationToken.None) != null)
                continue;
            clock.Advance(TimeSpan.FromMilliseconds(ZoneCombat.PlayerMeleeHitDelayMs));
            await world.RunCombatTickAsync(CancellationToken.None);
            clock.Advance(TimeSpan.FromMilliseconds(ZoneCombat.AutoAttackIntervalMs - ZoneCombat.PlayerMeleeHitDelayMs));
            await world.RunCombatTickAsync(CancellationToken.None);
        }

        clock.Advance(TimeSpan.FromMilliseconds(ZoneCombat.CorpseDecayMs));
        world.AdvanceSpawnSystem();
        ZoneEntity respawned = default!;
        bool found = false;
        for (int tick = 0; tick < 30; tick++)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            world.AdvanceSpawnSystem();
            if (world.TryGetEntityById(gremlin.ObjectId, out respawned) && !respawned.Dead && respawned.CurHp > 0)
            {
                found = true;
                break;
            }
        }

        Assert.True(found);
        Assert.True(world.TryGetEntityById(gremlin.ObjectId, out respawned));
        Assert.Equal(2u, respawned.WireGeneration);
        Assert.Equal(2u, ((EntityIdMap)world.EntityWireGenerations).ToEntityId(gremlin.ObjectId).Generation);

        var map = (EntityIdMap)world.EntityWireGenerations;
        var fanout = new NetKnownlistFanout(world, map, new NetPresenceHub(), _ => 300, _ => 0);
        var spawnFrame = fanout.EncodeKnownlistDiffNetFrames(session.ObjectId, [gremlin.ObjectId], [])
            .Single(f => f.Opcode == NetOpcode.EntitySpawn);
        var wireSpawn = NetCodec.DecodeEntitySpawn(spawnFrame.Payload);
        Assert.Equal(2u, wireSpawn.EntityGeneration);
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
        var registry = (EntityIdMap)bench.World.EntityWireGenerations;
        registry.BeginLife(attacker.Player.ObjectId);
        registry.BeginLife(attacker.Player.ObjectId);
        attacker.Player.WireGeneration = 3;
        registry.BeginLife(mob.ObjectId);
        mob.WireGeneration = 2;

        _ = await bench.World.TrySelectTargetAsync(attacker.Session, mob.ObjectId, CancellationToken.None);
        _ = await bench.World.TryAttackAsync(attacker.Session, mob.ObjectId, CancellationToken.None);

        var attack = bench.Rec.Of(nameof(IWorldEventPublisher.FanoutAttackState))
            .Select(a => a[1])
            .OfType<AttackMsg>()
            .LastOrDefault();
        Assert.NotNull(attack);
        Assert.Equal(3u, attack.AttackerWireGeneration);
        Assert.Equal(2u, attack.TargetWireGeneration);
        Assert.NotEqual(attack.AttackerWireGeneration, attack.TargetWireGeneration);
    }

    [Fact]
    public async Task Knownlist_enter_encodes_live_entity_generation_not_placeholder()
    {
        using var bench = new WorldBench(LoadTestCombatSettings.Disabled);
        var watcher = await bench.EnterAsync();
        var relogger = await bench.EnterAsync(x: watcher.Player.X + 50);
        Assert.Equal(1u, relogger.Player.WireGeneration);
        await bench.World.LeaveAsync(relogger.Session, CancellationToken.None);
        var relog = ZoneHandoffTestKit.NewRelogSession(relogger, bench.Now());
        Assert.True(await bench.World.TryEnterAsync(relog, CancellationToken.None));
        Assert.True(bench.World.TryGetLivePlayer(relog, out var relogged));
        Assert.Equal(2u, relogged.WireGeneration);

        var map = (EntityIdMap)bench.World.EntityWireGenerations;
        var fanout = new NetKnownlistFanout(bench.World, map, new NetPresenceHub(), _ => 300, _ => 0);
        var frames = fanout.EncodeKnownlistDiffNetFrames(watcher.Player.ObjectId, [relogged.ObjectId], []);

        var spawn = frames.Single(f => f.Opcode == NetOpcode.EntitySpawn && f.PeerObjectId == 0);
        var msg = NetCodec.DecodeEntitySpawn(spawn.Payload);
        Assert.Equal(2u, msg.EntityGeneration);
    }

    [Fact]
    public async Task Monster_race_runner_despawn_delivered_after_announce_assigns_generation()
    {
        const int derbyX = 11714;
        const int derbyY = 181706;
        const int derbyZ = -3552;
        long cycleStart = 2_000_000_000_000;
        var clock = new SteppedClock(DateTimeOffset.FromUnixTimeMilliseconds(cycleStart));
        using var bench = new WorldBench(LoadTestCombatSettings.Disabled, clock: () => clock.Now);
        var store = new MemoryMonsterRaceStore();
        store.Save(new MonsterRace.MonsterRaceSnapshot
        {
            CycleStartUnixMs = cycleStart,
            LastHandledCountdown = -1,
            State = MonsterRace.MonsterRaceState.AcceptingBets,
            RaceNumber = 1
        });
        var board = new MonsterRaceBoard(
            cycleStart,
            bench.Game.Items,
            TestCatalogs.Npcs,
            () => 900_001,
            MonsterRaceSettings.Mobius,
            store);
        bench.World.UseMonsterRace(board);
        _ = await bench.EnterAsync(x: derbyX, y: derbyY, z: derbyZ, clearRecorder: false);

        int slowPeriod = ZoneSimulationSettings.SlowPeriodTicks;
        for (int i = 0; i < slowPeriod; i++)
            bench.World.StepSimulation();

        var map = (EntityIdMap)bench.World.EntityWireGenerations;
        Assert.Equal(MonsterRaceState.AcceptingBets, bench.World.MonsterRace.State);
        Assert.NotEmpty(bench.World.MonsterRace.Runners);
        int[] openCodes = MonsterRaceSettings.Mobius.PacketCodes[0];
        Assert.False(openCodes[0] == 0, "Mobius open packet uses code -1; SendSpeeds on the order is false at sec 0");
        foreach (var runner in bench.World.MonsterRace.Runners)
        {
            Assert.True(map.TryGetGeneration(runner.ObjectId, out uint openGen));
            Assert.True(openGen > 0,
                $"runner {runner.ObjectId} missing generation after open MonRaceInfo (State=AcceptingBets)");
        }

        Assert.NotEmpty(bench.Rec.Of(nameof(IWorldEventPublisher.FanoutMonRaceInfo)));

        bench.Rec.Calls.Clear();
        clock.Advance(TimeSpan.FromSeconds(1140));
        for (int i = 0; i < slowPeriod; i++)
            bench.World.StepSimulation();
        var despawns = bench.Rec.Of(nameof(IWorldEventPublisher.FanoutEntityDespawn));
        Assert.NotEmpty(despawns);
        Assert.All(despawns, call =>
        {
            uint gen = (uint)call[2]!;
            Assert.NotEqual(0u, gen);
            Assert.True(map.TryGetGeneration((int)call[1]!, out uint registryGen));
            Assert.Equal(registryGen, gen);
        });
    }

    [Fact]
    public async Task Knownlist_despawn_uses_generation_captured_before_registry_advances()
    {
        using var bench = new WorldBench(LoadTestCombatSettings.Disabled);
        var watcher = await bench.EnterAsync();
        var subject = await bench.EnterAsync(x: watcher.Player.X + 40);
        var captured = KnownlistRemoval.Capture(bench.World, [subject.ObjectId]);
        Assert.Equal(subject.Player.WireGeneration, captured[0].WireGeneration);

        await bench.World.LeaveAsync(subject.Session, CancellationToken.None);
        var relog = ZoneHandoffTestKit.NewRelogSession(subject, bench.Now());
        Assert.True(await bench.World.TryEnterAsync(relog, CancellationToken.None));
        Assert.True(bench.World.TryGetLivePlayer(relog, out var relogged));
        Assert.Equal(subject.Player.WireGeneration + 1, relogged.WireGeneration);

        var map = (EntityIdMap)bench.World.EntityWireGenerations;
        var fanout = new NetKnownlistFanout(bench.World, map, new NetPresenceHub(), _ => 300, _ => 0);
        var despawnGen = NetCodec.DecodeEntityDespawn(
            fanout.EncodeKnownlistDiffNetFrames(watcher.Player.ObjectId, [], captured)
                .Single(f => f.Opcode == NetOpcode.EntityDespawn && f.PeerObjectId == 0)
                .Payload).EntityGeneration;
        Assert.Equal(subject.Player.WireGeneration, despawnGen);
        Assert.NotEqual(relogged.WireGeneration, despawnGen);
    }

    sealed class SteppedClock(DateTimeOffset start)
    {
        public DateTimeOffset Now { get; private set; } = start;

        public void Advance(TimeSpan delta) => Now += delta;
    }
}