using Fineage.Game.Skills;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Simulation;
using Fineage.Zone.Geo;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Mobius <c>ImmobileBuff</c> / <c>ImmobilePetBuff</c> (Ultimate Defense 110 and relatives): movement and approach only.
/// Refs #1481.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ImmobileBuffUltimateDefenseTests
{
    const int UltimateDefense = 110;
    const int WyvernAegis = 327;
    const int Zealot = 420;
    const int Vengeance = 368;
    const int ImmobilePet = 1299;
    const int Sleep = 1069;
    const int Root = 107;
    const int X = 49000, Y = 50000, Z = -3000;

    static SkillDefinition Skill(NetTestKit kit, int id) =>
        kit.Game.Skills.Find(id) ?? throw new InvalidOperationException($"skill {id} missing");

    static void ApplySkillAbnormal(NetTestKit kit, int skillId, ZoneEntity target, ZoneEntity? attacker = null, int level = 1)
    {
        var template = Skill(kit, skillId);
        Assert.True(template.TryLevelData(level, out var levelData));
        Assert.True(kit.World.ApplyAbnormalFromSkill(template, levelData, target, attacker: attacker ?? target));
    }

    static async Task RunCombatStepsAsync(NetTestKit kit, int steps, int stepMs = 200)
    {
        for (int i = 0; i < steps; i++)
        {
            kit.Now = kit.Now.AddMilliseconds(stepMs);
            await kit.World.RunCombatTickAsync(CancellationToken.None);
        }
    }

    static bool WithinSummonFollowRange(ZoneEntity summon, ZoneEntity owner) =>
        (long)(summon.X - owner.X) * (summon.X - owner.X) + (long)(summon.Y - owner.Y) * (summon.Y - owner.Y) <=
        (long)ZoneWorld.SummonFollowRange * ZoneWorld.SummonFollowRange;

    [Fact]
    public async Task Ultimate_defense_blocks_move_until_expiry_then_restores()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync();
        ApplySkillAbnormal(kit, UltimateDefense, player);

        Assert.True(ZoneWorld.IsImmobilized(player));
        Assert.Equal(ActionProtocol.Immobilized,
            await kit.World.TryMoveAsync(session, player.X + 300, player.Y, player.Z, CancellationToken.None));

        long expiry = player.Abnormals.Single(a => a.Id == UltimateDefense).ExpiresAtUnixMs;
        kit.AdvanceToTickCovering(expiry + 1);
        await kit.World.RunAbnormalTickAsync(CancellationToken.None);
        Assert.False(ZoneWorld.IsImmobilized(player));
        Assert.Null(await kit.World.TryMoveAsync(session, player.X + 200, player.Y, player.Z, CancellationToken.None));
    }

    [Fact]
    public async Task Wyvern_aegis_and_zealot_PD_UP_SPECIAL_without_immobile_buff_still_move()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync();
        ApplySkillAbnormal(kit, WyvernAegis, player, level: 1);
        Assert.False(ZoneWorld.IsImmobilized(player));
        Assert.Null(await kit.World.TryMoveAsync(session, player.X + 150, player.Y, player.Z, CancellationToken.None));

        player.Abnormals.Clear();
        ApplySkillAbnormal(kit, Zealot, player, level: 1);
        Assert.False(ZoneWorld.IsImmobilized(player));
        Assert.Null(await kit.World.TryMoveAsync(session, player.X + 150, player.Y, player.Z, CancellationToken.None));
    }

    [Fact]
    public async Task Attacks_and_skills_still_allowed_under_ultimate_defense()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled,
            spawns: SpawnCatalog.LoadDefault(), map: "elven_starting");
        var mob = kit.World.FirstAttackableNpc()!;
        var (session, player) = await kit.EnterAsync(classId: 0, race: 0, level: 5, x: mob.X + 40, y: mob.Y, z: mob.Z);
        const int powerStrike = 3;
        const int squiresSword = 2369;
        player.Inventory!.Equip(player.Inventory.Add(squiresSword));
        player.KnownSkills[powerStrike] = 1;
        ApplySkillAbnormal(kit, UltimateDefense, player);

        Assert.True(ZoneWorld.IsImmobilized(player));
        Assert.Null(await kit.World.TryAttackAsync(session, mob.ObjectId, CancellationToken.None, forced: false));
        Assert.Null(await kit.World.TrySkillUseAsync(session, powerStrike, mob.ObjectId, CancellationToken.None));
    }

    [Fact]
    public async Task Mid_move_immobile_buff_stops_and_owner_gets_zero_move_state()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (bridge, recorder) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        var (session, player) = await kit.EnterAsync();

        Assert.Null(await kit.World.TryMoveAsync(session, player.X + 500, player.Y, player.Z, CancellationToken.None));
        Assert.True(player.MoveActive);
        recorder.Calls.Clear();

        ApplySkillAbnormal(kit, UltimateDefense, player);

        Assert.False(player.MoveActive);
        var ownerStops = recorder.Of("FanoutMoveState")
            .Where(a => a[0] is IReadOnlyList<int> watchers &&
                        watchers.Count == 1 && watchers[0] == player.ObjectId &&
                        (int)a[1]! == player.ObjectId &&
                        (int)a[3]! == (int)a[6]!).ToList();
        Assert.NotEmpty(ownerStops);
        Assert.All(ownerStops, args => Assert.Equal(player.X, args[3]));
    }

    sealed class NeverLandDebuffRandom : Random
    {
        public override int Next(int maxValue) => maxValue > 0 ? maxValue - 1 : 0;
        public override int Next(int minValue, int maxValue) => maxValue > minValue ? maxValue - 1 : minValue;
    }

    [Fact]
    public async Task Resisted_debuff_does_not_stop_an_active_run()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled,
            spawns: SpawnCatalog.LoadDefault(), map: "elven_starting",
            combatRandom: new NeverLandDebuffRandom());
        var mob = kit.World.FirstAttackableNpc()!;
        mob.Level = 1;
        var (session, player) = await kit.EnterAsync(level: 80, x: mob.X + 40, y: mob.Y, z: mob.Z);
        var (bridge, _) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        Assert.Null(await kit.World.TryMoveAsync(session, player.X + 400, player.Y, player.Z, CancellationToken.None));
        Assert.True(player.MoveActive);

        var sleep = Skill(kit, Sleep);
        Assert.True(sleep.TryLevelData(1, out var sleepLv));
        Assert.False(kit.World.ApplyAbnormalFromSkill(sleep, sleepLv, player, force: false, attacker: mob));
        Assert.False(HasUd(player));
        Assert.True(player.MoveActive);
    }

    [Fact]
    public async Task New_approach_does_not_start_under_ultimate_defense()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled,
            spawns: SpawnCatalog.LoadDefault(), map: "elven_starting");
        var mob = kit.World.FirstAttackableNpc()!;
        var (bridge, _) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        var (session, player) = await kit.EnterAsync(classId: 0, race: 0, level: 5, x: mob.X + 400, y: mob.Y, z: mob.Z);
        player.Inventory!.Equip(player.Inventory.Add(2369));
        ApplySkillAbnormal(kit, UltimateDefense, player);
        int xBefore = player.X;
        Assert.Null(await kit.World.TryAttackAsync(session, mob.ObjectId, CancellationToken.None, forced: false));
        Assert.False(player.MoveActive);
        Assert.Equal(xBefore, player.X);
    }

    [Fact]
    public async Task TickQueuedMoves_clears_move_queued_while_ultimate_defense_active()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync();
        int originX = player.X;
        ApplySkillAbnormal(kit, UltimateDefense, player);
        player.Intent.QueuedMove = new MoveToMsg
        {
            ObjectId = player.ObjectId,
            DestX = player.X + 300,
            DestY = player.Y,
            DestZ = player.Z,
            OriginX = player.X,
            OriginY = player.Y,
            OriginZ = player.Z
        };

        kit.AdvanceToTickCovering(kit.Now.ToUnixTimeMilliseconds() + ZoneSimulationSettings.StepMilliseconds);
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);

        Assert.Null(player.Intent.QueuedMove);
        Assert.Equal(originX, player.X);
    }

    [Fact]
    public async Task Sit_down_refused_under_ultimate_defense()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync();
        ApplySkillAbnormal(kit, UltimateDefense, player);
        Assert.Equal(ActionProtocol.Immobilized,
            await kit.World.TryCharacterActionAsync(session, ActionProtocol.SitStand, 0, CancellationToken.None));
        Assert.False(player.Sitting);
    }

    [Fact]
    public async Task Rooted_player_can_sit_while_move_stays_blocked()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync();
        long now = kit.Now.ToUnixTimeMilliseconds();
        Assert.True(ZoneAbnormals.Apply(player.Abnormals, Root, 1, durationSeconds: 120, nowUnixMs: now,
            skillLevel: 1, slot: "ROOT_MAGICALLY"));
        Assert.True(ZoneWorld.IsImmobilized(player));
        Assert.Equal(ActionProtocol.Immobilized,
            await kit.World.TryMoveAsync(session, player.X + 100, player.Y, player.Z, CancellationToken.None));
        Assert.Null(await kit.World.TryCharacterActionAsync(session, ActionProtocol.SitStand, 0, CancellationToken.None));
        await kit.FinishSitTransitionAsync();
        Assert.True(player.Sitting);
    }

    [Fact]
    public async Task Validate_position_tolerance_tightened_under_ultimate_defense()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync();
        ApplySkillAbnormal(kit, UltimateDefense, player);
        int sx = player.X, sy = player.Y, sz = player.Z;

        Assert.True(
            kit.World.ValidateClientPosition(session, sx + ZoneWorld.ValidateCcImmobilizedMaxXyDrift + 5, sy, sz,
                out _, out _));
        Assert.False(
            kit.World.ValidateClientPosition(session, sx + ZoneWorld.ValidateCcImmobilizedMaxXyDrift - 2, sy, sz,
                out _, out _));
    }

    [Fact]
    public async Task Vengeance_debuff_on_enemy_does_not_immobilize_victim()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled,
            spawns: SpawnCatalog.LoadDefault(), map: "elven_starting");
        var mob = kit.World.FirstAttackableNpc()!;
        var (_, paladin) = await kit.EnterAsync();
        var template = Skill(kit, Vengeance);
        Assert.True(template.TryLevelData(1, out var levelData));
        Assert.True(kit.World.ApplyAbnormalFromSkill(template, levelData, mob, attacker: paladin));
        Assert.False(ZoneWorld.IsImmobilized(mob));
    }

    [Fact]
    public async Task Vengeance_self_abnormal_immobilizes_caster_only()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (_, player) = await kit.EnterAsync();
        var template = Skill(kit, Vengeance);
        Assert.True(template.TryLevelData(1, out var levelData));
        Assert.True(kit.World.ApplyAbnormalFromSkill(template, levelData, player, attacker: player));
        Assert.True(ZoneWorld.IsImmobilized(player));
    }

    [Fact]
    public async Task Abnormal_snapshot_includes_ultimate_defence_visual()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (_, player) = await kit.EnterAsync();
        ApplySkillAbnormal(kit, UltimateDefense, player);
        var snap = kit.World.AbnormalSnapshot(player);
        var row = Assert.Single(snap.Effects, e => e.Id == UltimateDefense);
        Assert.Equal("ULTIMATE_DEFENCE", row.Visual);
    }

    [Fact]
    public async Task Immobile_pet_buff_holds_servitor_until_expiry_then_follows_owner_again()
    {
        var kit = new NetTestKit(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            spawns: SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
            {
                ["summons"] = new("summons", true, [])
            }),
            map: "summons",
            geo: GeoEngine.Empty);
        var (bridge, _) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        var (session, player) = await kit.EnterAsync(classId: 25, race: 0, level: 40);
        player.KnownSkills[1111] = 1;
        player.Inventory!.Add(1458, 10);
        Assert.Null(await kit.World.TrySkillUseAsync(session, 1111, 0, CancellationToken.None));
        kit.World.ResolvePendingHitNow(player);
        var summon = kit.World.SummonOfOnStep(player);
        Assert.NotNull(summon);
        Assert.True(summon!.Summon!.Following);

        ApplySkillAbnormal(kit, ImmobilePet, summon, attacker: player);
        int anchorX = summon.X;
        int ownerX = player.X;
        int farX = ownerX + 600;
        player.X = session.X = farX;
        await RunCombatStepsAsync(kit, 10);
        Assert.InRange(summon.X, anchorX - 5, anchorX + 5);
        long distWhileImmobile = DistSq(summon, player);
        Assert.True(distWhileImmobile > (long)(ZoneWorld.SummonFollowRange + 80) * (ZoneWorld.SummonFollowRange + 80));

        long expiry = summon.Abnormals.Single(a => a.Id == ImmobilePet).ExpiresAtUnixMs;
        ZoneAbnormals.TickExpired(summon.Abnormals, expiry + 1);
        Assert.False(ZoneWorld.IsImmobilized(summon));
        await RunCombatStepsAsync(kit, 50);
        Assert.True(WithinSummonFollowRange(summon, player),
            "servitor should close on the owner again after ImmobilePetBuff expires");
    }

    [Fact]
    public async Task Npc_ultimate_defense_adjacent_mob_still_melees_player()
    {
        const int mobId = 9_700_5044;
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled,
            SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
            {
                ["ud-npc"] = new("ud-npc", true,
                [
                    new SpawnNpcDefinition(mobId, 20_001, "Gremlin",
                        NetTestKit.ElfX + 30, NetTestKit.ElfY, NetTestKit.ElfZ, 0, true, 50_000, 1f, 1f, 60, 0, "",
                        "Monster", Level: 10, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0,
                        ClanHelpRange: 0, Clans: [], Lethalable: true)
                ])
            }), "ud-npc");
        var (_, player) = await kit.EnterAsync(classId: 0, race: 0, x: NetTestKit.ElfX + 35, y: NetTestKit.ElfY,
            z: NetTestKit.ElfZ);
        Assert.True(kit.World.TryGetEntityById(mobId, out var mob));
        int hpBefore = player.CurHp = player.MaxHp = 10_000;
        ApplySkillAbnormal(kit, UltimateDefense, mob);
        Assert.True(ZoneWorld.IsImmobilized(mob));
        kit.World.SetAggroTarget(mob, player.ObjectId);
        mob.NextMobAttackMs = 0;
        mob.CastingUntilMs = 0;
        await kit.World.RunCombatTickAsync(CancellationToken.None);
        Assert.True(
            mob.Attack.SwingStartUnixMs > 0,
            "adjacent immobile NPC must begin a melee swing on the combat tick (Mobius ImmobileBuff still attacks in range)");
        int hitMs = ZoneCombat.HitTimeMs(253);
        kit.World.RunCombatTimersUntil(mob.Attack.SwingStartUnixMs + hitMs + 1);
        Assert.True(player.CurHp < hpBefore, "adjacent NPC under ImmobileBuff must still land melee");
    }

    [Fact]
    public async Task Live_net_move_under_ultimate_defense_sends_zero_move_state()
    {
        var rig = await NetMoveVisibilityRig.StartAsync(CancellationToken.None);
        await using var _ = rig;
        var who = await rig.JoinAsync(X, Y, Z);
        RigApplyUd(rig, who.Entity);
        int sx = who.Entity.X;
        await who.DrainAsync();
        await who.MoveAsync(sx + 200, Y, Z);
        rig.StepTicks(1);
        var frames = await who.DrainAsync();
        var move = Assert.Single(frames.Where(f => f.Opcode == NetOpcode.MoveState)
            .Select(f => NetCodec.DecodeMoveState(f.Payload))
, m => m.EntityValue == who.EntityValue);
        Assert.Equal(sx, move.DestX);
        Assert.Equal(sx, move.OriginX);
    }

    static bool HasUd(ZoneEntity player) =>
        player.Abnormals.Any(a => a.Id == UltimateDefense);

    static long DistSq(ZoneEntity a, ZoneEntity b)
    {
        long dx = a.X - b.X, dy = a.Y - b.Y;
        return dx * dx + dy * dy;
    }

    static void RigApplyUd(NetMoveVisibilityRig rig, ZoneEntity player)
    {
        var template = TestCatalogs.Game.Skills.Find(UltimateDefense)!;
        template.TryLevelData(1, out var level);
        rig.World.RunOnWorldThread(() =>
            Assert.True(rig.World.ApplyAbnormalFromSkill(template, level, player)));
    }
}