using System.Linq;
using System.Reflection;
using Fineage.Accounts;
using Fineage.Game;
using Fineage.Login;
using Fineage.Net.Contract;
using Fineage.Net.Host;
using Fineage.Protocol;
using Fineage.Testing;
using Fineage.Zone.Combat;
using Fineage.Zone.Net;
using Fineage.Zone.Npcs;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// aCis Interlude C6 <c>FuncMoveSpeed</c> / <c>runSpd</c> parity (#1511): template DEX × base speed for all creatures.
/// </summary>
public sealed class ServitorRunSpeedTests
{
    const int SummonKat = 1111;

    /// <summary>Mobius <c>statBonus.xml</c> DEX 30.</summary>
    const float Dex30Bonus = 1.1f;

    /// <summary>Mobius DEX 35 (hand check for the DEX gate).</summary>
    const float Dex35Bonus = 1.15f;

    /// <summary>Kat the Cat 14111: <c>data/npcs.json</c> run 120 / walk 80 / dex 30 (raw base, not DEX-folded).</summary>
    const float KatBaseRun = 120f;
    const float KatBaseWalk = 80f;

    const float KatLiveRun = KatBaseRun * Dex30Bonus;
    const float KatLiveWalk = KatBaseWalk * Dex30Bonus;

    /// <summary>Silvia 30003: aCis/mobius merchant row run 120 / walk 50 / DEX 30.</summary>
    const int SilviaNpcId = 30003;

    static (float Run, float Walk) AcisFoldedMove(NpcTemplate template) =>
        (template.RunSpeed * Dex30Bonus, template.WalkSpeed * Dex30Bonus);

    static async Task<(NetTestKit Kit, ZoneEntity Player)> SetupOwnerAsync()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (_, player) = await kit.EnterAsync(classId: 18, level: 40);
        player.KnownSkills[SummonKat] = 1;
        return (kit, player);
    }

    static List<(int MoverId, int[] Watchers, float Run, float Walk)> ChangeMovePackets(NetBridgeRecorder rec) =>
        rec.Of(nameof(IWorldEventPublisher.FanoutChangeMoveType))
            .Select(a => (
                (int)a[1]!,
                ((IReadOnlyList<int>)a[0]!).ToArray(),
                (float)a[4]!,
                (float)a[5]!))
            .ToList();

    [Fact]
    public async Task Kat_the_cat_servitor_folds_dex_and_template_bases_at_spawn()
    {
        var (kit, player) = await SetupOwnerAsync();
        var kat = kit.World.SpawnServitor(player, SummonKat, 1)!;

        Assert.Equal(14111, kat.NpcId);
        Assert.Equal(30, kat.Dex);
        Assert.Equal(KatBaseRun, kat.BaseRunSpeed, 3);
        Assert.Equal(KatBaseWalk, kat.BaseWalkSpeed, 3);
        Assert.Equal(KatLiveRun, kat.RunSpeed, 3);
        Assert.Equal(KatLiveWalk, kat.WalkSpeed, 3);
        Assert.Equal(kat.RunSpeed, ZoneWorld.MoveSpeedOf(kat), 3);
    }

    [Fact]
    public void Kat_wire_spawn_carries_folded_run_and_walk_speeds()
    {
        var kat = new ZoneEntity
        {
            ObjectId = 42,
            Kind = ZoneEntityKind.Npc,
            NpcId = 14111,
            Name = "Kat the Cat",
            RunSpeed = KatLiveRun,
            WalkSpeed = KatLiveWalk,
            Running = true,
            MaxHp = 100,
            CurHp = 100,
        };
        var spawn = NetEnterWorldProjector.BuildNpcSpawn(kat, new EntityId(42, 1));
        Assert.Equal(KatLiveRun, spawn.RunSpeed, 3);
        Assert.Equal(KatLiveWalk, spawn.WalkSpeed, 3);
    }

    [Fact]
    public async Task Servitor_wind_walk_and_slow_use_the_same_runSpd_pipeline_as_players()
    {
        var (kit, player) = await SetupOwnerAsync();
        var kat = kit.World.SpawnServitor(player, SummonKat, 1)!;
        float baseRun = KatLiveRun;
        float baseWalk = KatLiveWalk;

        ZoneAbnormals.Apply(kat.Abnormals, 1204, 1, 1200, kit.Now.ToUnixTimeMilliseconds(), 1);
        Assert.True(kit.World.RefreshRunSpeed(kat));
        Assert.Equal(baseRun + 20f, kat.RunSpeed, 3);
        Assert.Equal(baseWalk + 20f, kat.WalkSpeed, 3);

        kat.Abnormals.Clear();
        // aCis 1160 Slow 3: runSpd mul 0.5 (1100-1199.xml:724).
        ZoneAbnormals.Apply(kat.Abnormals, 1160, 3, 120, kit.Now.ToUnixTimeMilliseconds(), 3);
        kit.World.RefreshRunSpeed(kat);
        Assert.Equal(baseRun * 0.5f, kat.RunSpeed, 3);
        Assert.Equal(baseWalk * 0.5f, kat.WalkSpeed, 3);
    }

    [Fact]
    public async Task Servitor_dex_bonus_follows_template_stat_not_owner()
    {
        var (kit, player) = await SetupOwnerAsync();
        var kat = kit.World.SpawnServitor(player, SummonKat, 1)!;
        kat.Dex = 35;
        kit.World.RefreshRunSpeed(kat);
        Assert.Equal(KatBaseRun * Dex35Bonus, kat.RunSpeed, 3);
        Assert.Equal(KatBaseWalk * Dex35Bonus, kat.WalkSpeed, 3);
        Assert.NotEqual(player.RunSpeed, kat.RunSpeed);
    }

    [Fact]
    public async Task Wind_walk_expiry_on_servitor_restores_speed_and_sends_one_change_move_type()
    {
        var (bridge, rec) = NetBridgeRecorder.Create();
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        kit.World.NetBridge = bridge;
        var (_, player) = await kit.EnterAsync(classId: 18, level: 40);
        player.KnownSkills[SummonKat] = 1;
        var kat = kit.World.SpawnServitor(player, SummonKat, 1)!;
        kit.World.FanoutSpawnedNpc(kat);

        var wind = kit.Game.Skills.Require(1204);
        Assert.True(wind.TryLevelData(1, out var windLv));
        Assert.True(kit.World.ApplyAbnormalFromSkill(wind, windLv, kat, force: true, attacker: player, durationSeconds: 1));
        Assert.Equal(KatLiveRun + 20f, kat.RunSpeed, 3);

        rec.Calls.Clear();
        kit.Now = kit.Now.AddSeconds(2);
        await kit.World.RunAbnormalTickAsync(CancellationToken.None);

        Assert.Equal(KatLiveRun, kat.RunSpeed, 3);
        Assert.Equal(KatLiveWalk, kat.WalkSpeed, 3);
        var move = Assert.Single(ChangeMovePackets(rec), p => p.MoverId == kat.ObjectId);
        Assert.Equal(KatLiveRun, move.Run, 3);
        Assert.Equal(KatLiveWalk, move.Walk, 3);
    }

    [Fact]
    public async Task Change_move_type_recipients_are_watchers_in_range_not_far_players()
    {
        const int x0 = NetTestKit.ElfX, y0 = NetTestKit.ElfY, z0 = NetTestKit.ElfZ;
        var (bridge, rec) = NetBridgeRecorder.Create();
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, aoi: new Fineage.Zone.Interest.RangeAoi(2500));
        kit.World.NetBridge = bridge;
        var (_, owner) = await kit.EnterAsync(classId: 18, level: 40, x: x0, y: y0, z: z0);
        owner.KnownSkills[SummonKat] = 1;
        var (_, nearby) = await kit.EnterAsync(x: x0 + 80, y: y0, z: z0);
        var (_, far) = await kit.EnterAsync(x: x0 + 8000, y: y0, z: z0);

        var kat = kit.World.SpawnServitor(owner, SummonKat, 1)!;
        kit.World.FanoutSpawnedNpc(kat);
        rec.Calls.Clear();

        var wind = kit.Game.Skills.Require(1204);
        Assert.True(wind.TryLevelData(1, out var windLv));
        Assert.True(kit.World.ApplyAbnormalFromSkill(wind, windLv, kat, force: true, attacker: owner));

        var packets = ChangeMovePackets(rec).Where(p => p.MoverId == kat.ObjectId).ToList();
        var packet = Assert.Single(packets);
        Assert.Contains(nearby.ObjectId, packet.Watchers);
        Assert.Contains(owner.ObjectId, packet.Watchers);
        Assert.DoesNotContain(far.ObjectId, packet.Watchers);
    }

    [Fact]
    public async Task Mid_move_speed_buff_updates_client_and_next_tick_distance()
    {
        var (bridge, rec) = NetBridgeRecorder.Create();
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        kit.World.NetBridge = bridge;
        var (_, player) = await kit.EnterAsync(classId: 18, level: 40);
        player.KnownSkills[SummonKat] = 1;
        await kit.EnterAsync();
        var kat = kit.World.SpawnServitor(player, SummonKat, 1)!;
        kit.World.FanoutSpawnedNpc(kat);
        kit.World.StepSimulationWithoutEconomyWait();
        kat.Summon!.Following = kat.Summon.StartFollow = false;
        float baseRun = kat.RunSpeed;
        int startX = kat.X;

        kat.MoveDestX = kat.X + 600;
        kat.MoveDestY = kat.Y;
        kat.MoveDestZ = kat.Z;
        kit.World.SetMoveActive(kat, true);
        kat.MoveLastTickMs = kit.Now.ToUnixTimeMilliseconds();

        kit.Now = kit.Now.AddSeconds(1);
        await kit.World.RunCombatTickAsync(CancellationToken.None);
        int travelledSlow = kat.X - startX;
        Assert.InRange(travelledSlow, (int)(baseRun - 15), (int)(baseRun + 15));

        rec.Calls.Clear();
        var wind = kit.Game.Skills.Require(1204);
        Assert.True(wind.TryLevelData(2, out var windLv));
        Assert.True(kit.World.ApplyAbnormalFromSkill(wind, windLv, kat, force: true, attacker: player));
        float buffed = kat.RunSpeed;
        Assert.Equal(baseRun + 33f, buffed, 3);
        Assert.Contains(ChangeMovePackets(rec), p => p.MoverId == kat.ObjectId && Math.Abs(p.Run - buffed) < 0.01f);

        int xBefore = kat.X;
        kit.Now = kit.Now.AddSeconds(1);
        await kit.World.RunCombatTickAsync(CancellationToken.None);
        int travelledFast = kat.X - xBefore;
        Assert.True(travelledFast > travelledSlow + 10, $"buffed leg {travelledFast} should beat unbuffed {travelledSlow}");
    }

    [Fact]
    public void BuildNpcPawn_folds_acis_run_and_walk_before_world_registration()
    {
        var world = new ZoneWorld(loadTestCombat: LoadTestCombatSettings.Disabled, expertisePenalty: true,
            trainerSpLearn: true, adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate);
        var template = NpcCatalog.LoadDefault().Get(SilviaNpcId);
        var (acisRun, acisWalk) = AcisFoldedMove(template);
        var def = SpawnCatalog.FromTemplate(objectId: 80_003, template, x: 0, y: 0, z: 0, heading: 0, attackable: false);
        var mob = InvokeBuildNpcPawn(world, def);

        Assert.False(world.TryGetEntityById(def.ObjectId, out _), "pawn must not be registered yet");
        Assert.Equal(template.Dex, mob.Dex);
        Assert.Equal(template.RunSpeed, mob.BaseRunSpeed, 3);
        Assert.Equal(template.WalkSpeed, mob.BaseWalkSpeed, 3);
        Assert.Equal(acisRun, mob.RunSpeed, 3);
        Assert.Equal(acisWalk, mob.WalkSpeed, 3);
        Assert.NotEqual(mob.WalkSpeed, mob.BaseWalkSpeed);
    }

    [Fact]
    public void BuildNpcPawn_refresh_run_speed_does_not_fanout_packets()
    {
        var (bridge, rec) = NetBridgeRecorder.Create();
        var world = new ZoneWorld(loadTestCombat: LoadTestCombatSettings.Disabled, expertisePenalty: true,
            trainerSpLearn: true, adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate)
        {
            NetBridge = bridge
        };
        var template = NpcCatalog.LoadDefault().Get(SilviaNpcId);
        var def = SpawnCatalog.FromTemplate(objectId: 80_004, template, x: 0, y: 0, z: 0, heading: 0);
        InvokeBuildNpcPawn(world, def);
        Assert.DoesNotContain(rec.Calls, c => c.Method == nameof(IWorldEventPublisher.FanoutChangeMoveType));
    }

    [Fact]
    public async Task ApplyPetLevel_refresh_recomputes_acis_run_and_walk_when_live_speeds_stale()
    {
        const int WolfCollar = 2375;
        const int Wolf = 12077;
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync(classId: 0, level: 20);
        player.Inventory?.AddRestored(99, WolfCollar, 1, 0);
        int collarId = player.Inventory!.Items.Single(i => i.ItemId == WolfCollar).ObjectId;
        player.CastingUntilMs = 0;
        Assert.Null(await kit.World.TryUseItemAsync(session, collarId, CancellationToken.None));
        kit.World.ResolvePendingHitNow(player);
        var wolf = kit.World.SummonOfOnStep(player);
        Assert.NotNull(wolf);

        var npc = NpcCatalog.LoadDefault().Get(Wolf);
        var (acisRun, acisWalk) = AcisFoldedMove(npc);
        wolf!.SetLiveRunSpeed(0);
        wolf.SetLiveWalkSpeed(0);
        InvokeApplyPetLevel(kit.World, wolf, wolf.Summon!.Pet!, npc, wolf.Level);

        Assert.Equal(acisRun, wolf.RunSpeed, 3);
        Assert.Equal(acisWalk, wolf.WalkSpeed, 3);
    }

    [Fact]
    public async Task Pet_collar_summon_and_level_up_keep_acis_run_and_walk()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync(classId: 0, level: 20);
        const int WolfCollar = 2375;
        const int Wolf = 12077;
        player.Inventory?.AddRestored(99, WolfCollar, 1, 0);
        int collarId = player.Inventory!.Items.Single(i => i.ItemId == WolfCollar).ObjectId;
        player.CastingUntilMs = 0;
        Assert.Null(await kit.World.TryUseItemAsync(session, collarId, CancellationToken.None));
        kit.World.ResolvePendingHitNow(player);
        var wolf = kit.World.SummonOfOnStep(player);
        Assert.NotNull(wolf);

        var template = NpcCatalog.LoadDefault().Get(Wolf);
        var (run, walk) = AcisFoldedMove(template);
        Assert.Equal(run, wolf!.RunSpeed, 3);
        Assert.Equal(walk, wolf.WalkSpeed, 3);
        Assert.Equal(run, wolf.BaseRunSpeed * Dex30Bonus, 3);
        int levelBefore = wolf.Level;

        var petTemplate = kit.World.Pets.ByItem(WolfCollar)!;
        long need = petTemplate.ExpForLevel(levelBefore + 1) - wolf.Summon!.Pet!.Exp;
        Assert.True(need > 0);
        kit.World.AddPetExp(player, need + 1);
        Assert.Equal(levelBefore + 1, wolf.Level);

        Assert.Equal(run, wolf.RunSpeed, 3);
        Assert.Equal(walk, wolf.WalkSpeed, 3);
        Assert.Equal(template.RunSpeed, wolf.BaseRunSpeed, 3);
        Assert.Equal(template.WalkSpeed, wolf.BaseWalkSpeed, 3);
    }

    [Fact]
    public async Task Monster_spawn_folds_dex_and_wire_spawn_carries_live_speeds()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (_, player) = await kit.EnterAsync();

        const int Gremlin = 20001;
        var template = NpcCatalog.LoadDefault().Get(Gremlin);
        var mob = kit.World.SpawnFolkNpc(Gremlin, player.X, player.Y, player.Z);

        Assert.Equal(template.RunSpeed, mob.BaseRunSpeed, 3);
        Assert.Equal(template.WalkSpeed, mob.BaseWalkSpeed, 3);
        Assert.Equal(template.RunSpeed * Dex30Bonus, mob.RunSpeed, 3);
        Assert.Equal(template.WalkSpeed * Dex30Bonus, mob.WalkSpeed, 3);

        var spawn = NetEnterWorldProjector.BuildNpcSpawn(mob, EntityId.FromObjectId(mob.ObjectId, 1));
        Assert.Equal(mob.RunSpeed, spawn.RunSpeed, 3);
        Assert.Equal(mob.WalkSpeed, spawn.WalkSpeed, 3);
    }

    [Fact]
    public async Task Monster_runSpd_buff_applies_on_dex_folded_base()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        await kit.EnterAsync();

        const int SplinterStakatoDrone = 21511;
        var template = NpcCatalog.LoadDefault().Get(SplinterStakatoDrone);
        float liveRun = template.RunSpeed * Dex30Bonus;
        float liveWalk = template.WalkSpeed * Dex30Bonus;
        var mob = new ZoneEntity
        {
            ObjectId = 90_151,
            Kind = ZoneEntityKind.Npc,
            NpcId = SplinterStakatoDrone,
            RunSpeed = template.RunSpeed,
            WalkSpeed = template.WalkSpeed,
            Dex = template.Dex,
            Level = template.Level
        };
        kit.World.RefreshRunSpeed(mob);
        Assert.Equal(liveRun, mob.RunSpeed, 3);
        Assert.Equal(liveWalk, mob.WalkSpeed, 3);

        ZoneAbnormals.Apply(mob.Abnormals, 1204, 1, 1200, kit.Now.ToUnixTimeMilliseconds(), 1);
        kit.World.RefreshRunSpeed(mob);
        Assert.Equal(liveRun + 20f, mob.RunSpeed, 3);
        Assert.Equal(liveWalk + 20f, mob.WalkSpeed, 3);
    }

    [Fact]
    public async Task Pet_spawn_folds_dex_at_level()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync(classId: 0, level: 20);
        const int WolfCollar = 2375;
        const int Wolf = 12077;
        player.Inventory?.AddRestored(99, WolfCollar, 1, 0);
        int collarId = player.Inventory!.Items.Single(i => i.ItemId == WolfCollar).ObjectId;
        player.CastingUntilMs = 0;
        Assert.Null(await kit.World.TryUseItemAsync(session, collarId, CancellationToken.None));
        kit.World.ResolvePendingHitNow(player);
        var wolf = kit.World.SummonOfOnStep(player);
        Assert.NotNull(wolf);
        Assert.Equal(Wolf, wolf!.NpcId);

        var template = NpcCatalog.LoadDefault().Get(Wolf);
        Assert.Equal(30, wolf.Dex);
        Assert.Equal(template.RunSpeed * Dex30Bonus, wolf.RunSpeed, 3);
        Assert.Equal(template.WalkSpeed * Dex30Bonus, wolf.WalkSpeed, 3);
        Assert.Equal(template.RunSpeed, wolf.BaseRunSpeed, 3);

        var wire = NetEnterWorldProjector.BuildNpcSpawn(wolf, EntityId.FromObjectId(wolf.ObjectId, 1));
        Assert.Equal(template.RunSpeed * Dex30Bonus, wire.RunSpeed, 3);
        Assert.Equal(template.WalkSpeed * Dex30Bonus, wire.WalkSpeed, 3);
    }

    [Fact]
    public async Task Monster_template_dex_35_uses_stat_bonus_table()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (_, player) = await kit.EnterAsync();

        const int Tyrannosaurus = 22215;
        var template = NpcCatalog.LoadDefault().Get(Tyrannosaurus);
        var mob = kit.World.SpawnFolkNpc(Tyrannosaurus, player.X, player.Y, player.Z);

        Assert.Equal(30, mob.Dex);
        Assert.Equal(template.RunSpeed * Dex30Bonus, mob.RunSpeed, 3);
        Assert.Equal(template.WalkSpeed * Dex30Bonus, mob.WalkSpeed, 3);
        Assert.Equal(template.RunSpeed, mob.BaseRunSpeed, 3);
        Assert.Equal(template.RunSpeed * Dex30Bonus, kit.World.RunSpeedStat(mob, CombatStatMods.None, 0), 3);
    }

    [Fact]
    public async Task Monster_respawn_keeps_dex_scaled_run_speed()
    {
        using var _zone = ZoneHandoffTestKit.PinZoneId(out string zoneId);
        var gremlin = TalkingIsland.Gremlins[0];
        // Spawn rows override template bases (Cedric gremlins run 80/40); FuncMoveSpeed scales the live base.
        float liveRun = gremlin.RunSpeed * Dex30Bonus;
        float liveWalk = gremlin.WalkSpeed * Dex30Bonus;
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
            RespawnDelaySeconds: 1,
            RespawnRandomSeconds: 0,
            Title: gremlin.Title ?? "",
            NpcType: string.IsNullOrEmpty(gremlin.NpcType) ? "Monster" : gremlin.NpcType,
            Lethalable: true);
        var catalog = SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            [SpawnCatalog.DefaultMapId] = new(SpawnCatalog.DefaultMapId, Enabled: true, [row])
        });
        var clock = new SteppedRespawnClock(DateTimeOffset.UtcNow);
        var world = ZoneHandoffTestKit.OwnForZone(zoneId, new ZoneWorld(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            expertisePenalty: true,
            trainerSpLearn: true,
            spawnCatalog: catalog,
            clock: () => clock.Now,
            spawnRandom: new Random(0),
            adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));

        Assert.True(world.TryGetEntityById(gremlin.ObjectId, out var spawned));
        Assert.Equal(liveRun, spawned.RunSpeed, 3);
        Assert.Equal(liveWalk, spawned.WalkSpeed, 3);

        world.DespawnNpcNow(gremlin.ObjectId);
        Assert.DoesNotContain(gremlin.ObjectId, world.NpcObjectIds);
        clock.Advance(TimeSpan.FromSeconds(2));
        world.AdvanceSpawnSystem();
        Assert.True(world.TryGetEntityById(gremlin.ObjectId, out var respawned));
        Assert.Equal(liveRun, respawned.RunSpeed, 3);
        Assert.Equal(liveWalk, respawned.WalkSpeed, 3);
    }

    [Fact]
    public async Task Repeated_refresh_run_speed_does_not_double_apply_dex()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (_, player) = await kit.EnterAsync();
        var mob = kit.World.SpawnFolkNpc(20001, player.X, player.Y, player.Z);
        float once = mob.RunSpeed;
        Assert.False(kit.World.RefreshRunSpeed(mob));
        Assert.Equal(once, mob.RunSpeed, 3);
        Assert.False(kit.World.RefreshRunSpeed(mob));
    }

    [Fact]
    public async Task Monster_slow_debuff_fans_change_move_type_to_nearby_players()
    {
        const int x0 = 46045, y0 = 41251, z0 = -3440;
        var (bridge, rec) = NetBridgeRecorder.Create();
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        bench.World.NetBridge = bridge;
        var a = await bench.EnterAsync(x: x0, y: y0, z: z0);
        await bench.EnterAsync(x: x0 + 5000, y: y0, z: z0);

        var mob = bench.World.SpawnFolkNpc(20001, x0 + 80, y0, z0);
        bench.World.FanoutSpawnedNpc(mob);
        rec.Calls.Clear();

        var slow = bench.Game.Skills.Require(1160);
        Assert.True(slow.TryLevelData(3, out var slowLv));
        Assert.True(bench.World.ApplyAbnormalFromSkill(slow, slowLv, mob, force: true, attacker: a.Player));

        float expectedRun = mob.RunSpeed;
        var move = Assert.Single(ChangeMovePackets(rec), p => p.MoverId == mob.ObjectId);
        Assert.Equal(expectedRun, move.Run, 3);
        Assert.Contains(a.ObjectId, move.Watchers);
        Assert.True(mob.NetWatcherAudience.IsEmpty);
    }

    [Fact]
    public async Task Monster_despawn_clears_net_watcher_audience_and_index()
    {
        const int x0 = 46045, y0 = 41251, z0 = -3440;
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        var a = await bench.EnterAsync(x: x0, y: y0, z: z0);
        var mob = bench.World.SpawnFolkNpc(20001, a.Player.X + 80, a.Player.Y, a.Player.Z);
        bench.World.FanoutSpawnedNpc(mob);
        Assert.True(mob.NetWatcherAudience.IsEmpty);

        var slow = bench.Game.Skills.Require(1160);
        Assert.True(slow.TryLevelData(3, out var slowLv));
        bench.World.ApplyAbnormalFromSkill(slow, slowLv, mob, force: true, attacker: a.Player);
        Assert.True(mob.NetWatcherAudience.IsEmpty);

        bench.World.DespawnNpcNow(mob.ObjectId);
        bench.World.AssertWatcherIndexConsistent();
        Assert.Empty(bench.World.CopyNetWatcherIds(mob.ObjectId));
    }

    sealed class SteppedRespawnClock(DateTimeOffset start)
    {
        public DateTimeOffset Now { get; private set; } = start;

        public void Advance(TimeSpan delta) => Now += delta;
    }

    static ZoneEntity InvokeBuildNpcPawn(ZoneWorld world, SpawnNpcDefinition def)
    {
        var method = typeof(ZoneWorld).GetMethod("BuildNpcPawn", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("BuildNpcPawn not found");
        return (ZoneEntity)method.Invoke(world, [def, null, null])!;
    }

    static void InvokeApplyPetLevel(ZoneWorld world, ZoneEntity entity, PetState pet, NpcTemplate npc, int level)
    {
        var method = typeof(ZoneWorld).GetMethod("ApplyPetLevel", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("ApplyPetLevel not found");
        method.Invoke(world, [entity, pet, npc, level, false]);
    }
}