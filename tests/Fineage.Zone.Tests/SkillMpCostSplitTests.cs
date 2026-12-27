using System.Reflection;
using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Quests;
using Fineage.Game.Skills;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Mobius <c>beginCast</c> / <c>onMagicHitTimer</c> MP split (#1489).
/// </summary>
public sealed class SkillMpCostSplitTests
{
    const int WindStrike = 1177;
    const int SonicFocus = 8;
    const int Might = 1068;
    const int Resurrection = 1016;
    const int Volcano = 1419;
    const int SpellForce = 5105;
    const int MagicSymbol = 8876;
    const int Pumping = 1313;
    const int Archon = 27222;

    static (ZoneWorld World, ZoneEntity Player) PlayerWorld(int mp = 50_000)
    {
        var world = TestZoneWorld.Own(new ZoneWorld(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            expertisePenalty: true,
            trainerSpLearn: true,
            adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));
        var player = new ZoneEntity
        {
            ObjectId = 1,
            Kind = ZoneEntityKind.Player,
            ClassId = 25,
            Level = 40,
            MaxMp = mp,
            CurMp = mp,
            MaxHp = 5000,
            CurHp = 5000,
        };
        world.PlaceEntity(player);
        return (world, player);
    }

    [Fact]
    public void Launch_surcharge_counts_only_active_songs_on_second_dance_not_initial()
    {
        var game = GameData.LoadDefault();
        var songWind = game.Skills.Require(268);
        var danceWarrior = game.Skills.Require(271);
        songWind.TryLevelData(1, out var windLv);
        danceWarrior.TryLevelData(1, out var warriorLv);

        var (world, player) = PlayerWorld();
        long now = 1_800_000_000_000;

        int startMp = player.CurMp;
        world.PaySkillCost(player, songWind, windLv);
        Assert.True(world.TryPaySkillLaunchMpAtHit(player, songWind, windLv));
        Assert.Equal(startMp - 60, player.CurMp);

        player.Abnormals.Add(new ZoneAbnormalEntry
        {
            Id = 268,
            Value = 1,
            SkillLevel = 1,
            Slot = "SONG_OF_WIND",
            ExpiresAtUnixMs = now + 120_000
        });
        int launchWithOneActive = world.SkillMpLaunchCost(player, danceWarrior, warriorLv);
        Assert.Equal(60 + (int)Math.Ceiling(60 / 2d), launchWithOneActive);

        world.PaySkillCost(player, danceWarrior, warriorLv);
        Assert.True(world.TryPaySkillLaunchMpAtHit(player, danceWarrior, warriorLv));
        Assert.Equal(startMp - 60 - launchWithOneActive, player.CurMp);
    }

    [Fact]
    public async Task Attack_skill_does_not_leave_SkillCastChargeLaunchMp_for_a_later_item_schedule()
    {
        var (bridge, rec) = NetBridgeRecorder.Create();
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Fineage.Zone.Spawns.SpawnCatalog.LoadDefault(), "elven_starting");
        kit.World.NetBridge = bridge;
        var mob = kit.World.FirstAttackableNpc()!;
        var (_, p) = await kit.EnterAsync(classId: 25, x: mob.X + 100, y: mob.Y, z: mob.Z);
        p.KnownSkills[WindStrike] = 1;
        p.CurMp = 200;
        int mp = p.CurMp;

        Assert.Null(await kit.World.TrySkillUseAsync(p.Session!, WindStrike, mob.ObjectId, CancellationToken.None));
        Assert.NotNull(p.PendingHit);
        Assert.False(p.SkillCastChargeLaunchMp);

        var scrollSkill = new SkillDefinition(2014, "scroll", passive: false, operateType: "A1", targetType: "SELF",
            castRange: 40, reuseDelayMs: 0, abnormalTimeSeconds: 0, isDebuff: false,
            levels: [new SkillLevelData(1, mpConsume: 50, power: 0)]);
        InvokeScheduleEffect(kit.World, p, p, scrollSkill, 1, kit.Now.ToUnixTimeMilliseconds(), 1000);
        Assert.NotNull(p.PendingHit);
        Assert.False(p.PendingHit.ChargeLaunchMp);
        kit.World.ResolvePendingHitNow(p);
        Assert.Equal(mp - 2, p.CurMp);
        Assert.DoesNotContain(rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage)),
            args => args[1] is SystemMessageMsg m && m.Id == ZoneWorld.SysMsgNotEnoughMp);
    }

    [Fact]
    public async Task Might_buff_pays_initial_at_start_launch_at_hit_and_clears_charge_flag()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Fineage.Zone.Spawns.SpawnCatalog.LoadDefault(), "elven_starting");
        var (session, player) = await kit.EnterAsync(classId: 10, level: 40);
        player.KnownSkills[Might] = 1;
        player.CurMp = 500;
        int start = player.CurMp;

        Assert.Null(await kit.World.TrySkillUseAsync(session, Might, player.ObjectId, CancellationToken.None));
        Assert.Equal(start - 2, player.CurMp);
        Assert.False(player.SkillCastChargeLaunchMp);
        Assert.NotNull(player.PendingHit);

        await kit.World.CompleteCastNowAsync(session);
        Assert.Equal(start - 10, player.CurMp);
    }

    [Fact]
    public async Task Wind_strike_attack_pays_initial_then_launch_mp()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Fineage.Zone.Spawns.SpawnCatalog.LoadDefault(), "elven_starting");
        var mob = kit.World.FirstAttackableNpc()!;
        var (session, player) = await kit.EnterAsync(classId: 25, x: mob.X + 100, y: mob.Y, z: mob.Z);
        player.KnownSkills[WindStrike] = 1;
        player.CurMp = 200;
        int start = player.CurMp;

        Assert.Null(await kit.World.TrySkillUseAsync(session, WindStrike, mob.ObjectId, CancellationToken.None));
        Assert.Equal(start - 2, player.CurMp);

        await kit.World.CompleteCastNowAsync(session);
        Assert.Equal(start - 9, player.CurMp);
    }

    [Fact]
    public async Task Volcano_channel_pays_launch_mp_when_hit_time_meets_channel_end()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Fineage.Zone.Spawns.SpawnCatalog.LoadDefault(), "elven_starting");
        var mob = kit.World.FirstAttackableNpc()!;
        var (session, player) = await kit.EnterAsync(classId: 25, race: 1, level: 80, x: mob.X, y: mob.Y, z: mob.Z);
        player.KnownSkills[Volcano] = 1;
        player.Inventory!.Add(MagicSymbol, 1);
        long now = kit.Now.ToUnixTimeMilliseconds();
        player.Abnormals.Add(new ZoneAbnormalEntry
        {
            Id = SpellForce,
            Value = 3,
            SkillLevel = 3,
            Slot = "MAGICAL_STANCE",
            ExpiresAtUnixMs = now + 60_000
        });
        player.CurMp = 500;
        int start = player.CurMp;

        Assert.Null(await kit.World.TrySkillUseAsync(session, Volcano, mob.ObjectId, CancellationToken.None));
        Assert.True(player.ChannelLaunchMpPending);
        Assert.Equal(start - 36, player.CurMp);

        player.ChannelUntilMs = now;
        player.ChannelLaunchMpDueMs = now;
        kit.Now = DateTimeOffset.FromUnixTimeMilliseconds(now);
        await kit.World.RunCombatTickAsync(CancellationToken.None);

        Assert.False(player.ChannelLaunchMpPending);
        Assert.Equal(start - 72, player.CurMp);
    }

    [Fact]
    public async Task Fishing_pumping_fans_out_mp_after_instant_launch_payment()
    {
        var (bridge, rec) = NetBridgeRecorder.Create();
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Fineage.Zone.Spawns.SpawnCatalog.LoadDefault(), "elven_starting");
        kit.World.NetBridge = bridge;
        var (session, player) = await kit.EnterAsync(classId: 0, level: 40);
        player.KnownSkills[Pumping] = 1;
        player.Fishing = true;
        player.CurMp = 100;
        rec.Calls.Clear();

        Assert.Null(await kit.World.TrySkillUseAsync(session, Pumping, 0, CancellationToken.None));
        Assert.Equal(98, player.CurMp);

        var mpUpdates = rec.Of(nameof(IWorldEventPublisher.FanoutStatusUpdate))
            .Select(a => (StatusUpdateMsg)a[1]!)
            .Where(s => Array.IndexOf(s.AttributeIds, InterludeStatus.CurMp) >= 0)
            .ToList();
        Assert.Single(mpUpdates);
        Assert.Equal(98, mpUpdates[0].Values[Array.IndexOf(mpUpdates[0].AttributeIds, InterludeStatus.CurMp)]);
    }

    [Fact]
    public async Task Resurrection_fans_initial_mp_at_cast_start()
    {
        var (bridge, rec) = NetBridgeRecorder.Create();
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Fineage.Zone.Spawns.SpawnCatalog.LoadDefault(), "elven_starting");
        kit.World.NetBridge = bridge;
        var mob = kit.World.FirstAttackableNpc()!;
        var (healerSession, healer) = await kit.EnterAsync(classId: 10, level: 40, x: mob.X, y: mob.Y, z: mob.Z);
        var (_, dead) = await kit.EnterAsync(classId: 0, level: 20, x: mob.X + 20, y: mob.Y, z: mob.Z);
        kit.World.KillPlayerByNpcOnStep(dead, mob);
        healer.KnownSkills[Resurrection] = 1;
        healer.CurMp = 500;
        healerSession.SelectedTargetId = dead.ObjectId;
        rec.Calls.Clear();

        Assert.Null(await kit.World.TrySkillUseAsync(healerSession, Resurrection, dead.ObjectId, CancellationToken.None));

        var castMp = rec.Of(nameof(IWorldEventPublisher.FanoutStatusUpdate))
            .Select(a => (StatusUpdateMsg)a[1]!)
            .Single(s => Array.IndexOf(s.AttributeIds, InterludeStatus.CurMp) >= 0);
        Assert.Equal(488, castMp.Values[Array.IndexOf(castMp.AttributeIds, InterludeStatus.CurMp)]);
    }

    [Fact]
    public async Task Solo_guard_archon_buff_pays_full_mp_at_hit_and_clears_flag()
    {
        const int Saga = 73;
        const int Gladiator = 2;
        const int Marks = 7488;
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        var owner = await bench.EnterAsync(classId: Gladiator, level: 76, items: [new StoredItem(Marks, 700, -1)]);
        owner.Player.Quests.Add(Saga, QuestPhase.Started).Set("cond", "15");
        bench.World.ApplyQuestKillByNpcId(owner.Player, 21646);
        var archon = bench.World.FindNpcByTemplate(Archon)!;
        var stranger = await bench.EnterAsync(classId: Gladiator, level: 76, x: archon.X, y: archon.Y, z: archon.Z,
            clearRecorder: false);
        stranger.Player.KnownSkills[Might] = 1;
        stranger.Player.CurMp = 500;
        int start = stranger.Player.CurMp;

        Assert.Null(await bench.World.TrySkillUseAsync(stranger.Session, Might, archon.ObjectId, CancellationToken.None,
            ctrlPressed: true));
        Assert.Equal(start - 2, stranger.Player.CurMp);
        Assert.False(stranger.Player.SkillCastChargeLaunchMp);

        bench.World.ResolvePendingHitNow(stranger.Player);

        Assert.Equal(start - 10, stranger.Player.CurMp);
        Assert.False(stranger.Player.SkillCastChargeLaunchMp);
        bench.World.AdvanceQuestSpawns();
        Assert.Equal(0, bench.World.CountNpcByTemplate(Archon));
    }

    [Fact]
    public async Task Insufficient_mp_at_hit_aborts_without_damage_hp_cost_or_launch_clamp()
    {
        var (bridge, rec) = NetBridgeRecorder.Create();
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Fineage.Zone.Spawns.SpawnCatalog.LoadDefault(), "elven_starting");
        kit.World.NetBridge = bridge;
        var mob = kit.World.FirstAttackableNpc()!;
        var (s, p) = await kit.EnterAsync(classId: 25, x: mob.X + 100, y: mob.Y, z: mob.Z);
        p.KnownSkills[WindStrike] = 1;
        p.CurMp = 80;
        int mobHp = mob.CurHp;
        int playerHp = p.CurHp;

        Assert.Null(await kit.World.TrySkillUseAsync(s, WindStrike, mob.ObjectId, CancellationToken.None));
        p.CurMp = 3;
        kit.World.ResolvePendingHitNow(p);

        Assert.Equal(mobHp, mob.CurHp);
        Assert.Equal(playerHp, p.CurHp);
        Assert.Equal(3, p.CurMp);
        Assert.Null(p.PendingHit);
        Assert.Contains(rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage)),
            args => args[1] is SystemMessageMsg msg && msg.Id == ZoneWorld.SysMsgNotEnoughMp);
        Assert.NotEmpty(rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillCanceled)));
    }

    [Fact]
    public async Task Insufficient_launch_mp_skips_hp_consume_on_skill_with_both_costs()
    {
        var game = GameData.LoadDefault();
        var template = game.Skills.Require(SonicFocus);
        template.TryLevelData(1, out var levelData);
        Assert.True(levelData.HpConsume > 0);
        Assert.True(levelData.MpConsume > 0);

        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Fineage.Zone.Spawns.SpawnCatalog.LoadDefault(), "elven_starting");
        var (s, p) = await kit.EnterAsync(classId: 0, x: NetTestKit.ElfX, y: NetTestKit.ElfY, z: NetTestKit.ElfZ);
        p.KnownSkills[SonicFocus] = 1;
        p.CurMp = 100;
        p.CurHp = 500;
        int hpBefore = p.CurHp;

        Assert.Null(await kit.World.TrySkillUseAsync(s, SonicFocus, p.ObjectId, CancellationToken.None));
        Assert.True(p.PendingHit!.HpConsume > 0);
        p.CurMp = 2;
        kit.World.ResolvePendingHitNow(p);

        Assert.Equal(hpBefore, p.CurHp);
        Assert.Equal(2, p.CurMp);
        Assert.Null(p.PendingHit);
    }

    [Fact]
    public void Item_schedule_without_PaySkillCost_does_not_charge_launch_mp()
    {
        var game = GameData.LoadDefault();
        var template = game.Skills.Require(WindStrike);
        template.TryLevelData(1, out _);
        var (world, player) = PlayerWorld();
        player.SkillCastChargeLaunchMp = false;
        int mp = player.CurMp;

        InvokeScheduleEffect(world, player, player, template, 1, 1_800_000_000_000, 1000);
        Assert.NotNull(player.PendingHit);
        Assert.False(player.PendingHit.ChargeLaunchMp);
        world.ResolvePendingHitNow(player);

        Assert.Equal(mp, player.CurMp);
    }

    static void InvokeScheduleEffect(ZoneWorld world, ZoneEntity player, ZoneEntity target, SkillDefinition template, int level, long now,
        int hitTimeMs)
    {
        var effectType = typeof(ZoneWorld).GetNestedType("DeferredEffect", BindingFlags.NonPublic)!;
        var effect = Delegate.CreateDelegate(effectType, typeof(SkillMpCostSplitTests).GetMethod(
            nameof(NoopDeferredEffect), BindingFlags.Static | BindingFlags.NonPublic)!);
        var method = typeof(ZoneWorld).GetMethod("ScheduleEffect", BindingFlags.Instance | BindingFlags.NonPublic)!;
        method.Invoke(world, [player, target, template, level, now, hitTimeMs, effect, false]);
    }

    static void NoopDeferredEffect(ZoneEntity _, long __) { }
}