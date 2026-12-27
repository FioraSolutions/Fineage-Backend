using System.Reflection;
using Fineage.Game;
using Fineage.Game.Skills;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Mobius <c>beginCast</c> / <c>onMagicHitTimer</c> MP split (#1489): initial at cast start, launch at hit, dance surcharge on launch only.
/// </summary>
public sealed class SkillMpCostSplitTests
{
    public static TheoryData<string, int, int> PaySkillCostCallers { get; } = new()
    {
        { "ZoneWorldSkills.Channel", 1419, 1 },
        { "ZoneWorldFishing", FishingProtocol.PumpingSkillId, 1 },
        { "ZoneWorldManor.Sow", ManorProtocol.SowingSkillId, 1 },
        { "ZoneWorldSkills.Members.Support (heal)", 1217, 1 },
        { "ZoneWorldSkills.Members.Support (resurrection)", 1016, 1 },
        { "ZoneWorldSkills.RestorationAndSignet (restoration)", 419, 1 },
        { "ZoneWorldSkills.RestorationAndSignet (signet)", 455, 1 },
        { "ZoneWorldSkills.Effects (LifeScavenge)", 46, 1 },
        { "ZoneWorldSkills.Effects (LaunchHostileSkill)", 1177, 1 },
        { "ZoneWorldSkills.Members (friendly)", 1011, 1 },
        { "ZoneWorldSiege.Structures (StartStaticCast)", SiegeProtocol.BuildHeadquartersSkillId, 1 },
        { "ZoneWorldSkills.Area (hostile single)", 36, 1 },
        { "ZoneWorldSkills.Area (hostile area)", 129, 1 },
        { "ZoneWorldSkills.Escape", 1050, 1 },
        { "ZoneWorldSkills.OpenChest", 27, 1 },
        { "ZoneWorldSpoil.Members", 254, 1 },
        { "ZoneWorldPets (resurrect pet)", 2179, 1 },
        { "ZoneWorldRebalanceHp", 1335, 1 },
        { "ZoneWorldForceCharges", 8, 1 },
        { "ZoneWorldDispelByCategoryFriendly", 1409, 1 },
        { "ZoneWorldDispelBySlot", 453, 1 },
        { "CastMobiusAttack (attack path)", 1177, 1 },
    };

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

    [Theory]
    [MemberData(nameof(PaySkillCostCallers))]
    public void PaySkillCost_callers_charge_initial_then_launch_once(string caller, int skillId, int level)
    {
        _ = caller;
        var game = GameData.LoadDefault();
        var template = game.Skills.Find(skillId);
        Assert.NotNull(template);
        Assert.True(template.TryLevelData(level, out var levelData), $"skill {skillId} lv{level}");

        var (world, player) = PlayerWorld();
        int total = world.SkillMpTotalPrecheck(player, template, levelData);
        int initial = world.SkillMpInitialCost(player, template, levelData);
        int launch = world.SkillMpLaunchCost(player, template, levelData);
        Assert.Equal(initial + launch, total);

        int startMp = player.CurMp;
        world.PaySkillCost(player, template, levelData);
        Assert.Equal(startMp - initial, player.CurMp);
        Assert.True(player.SkillCastChargeLaunchMp);

        Assert.True(world.TryPaySkillLaunchMpAtHit(player, template, levelData));
        Assert.Equal(startMp - total, player.CurMp);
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

        Assert.Equal(0, world.SkillMpInitialCost(player, songWind, windLv));
        Assert.Equal(60, world.SkillMpLaunchCost(player, songWind, windLv));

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
        Assert.Equal(0, world.SkillMpInitialCost(player, danceWarrior, warriorLv));

        world.PaySkillCost(player, danceWarrior, warriorLv);
        Assert.True(world.TryPaySkillLaunchMpAtHit(player, danceWarrior, warriorLv));
        Assert.Equal(startMp - 60 - launchWithOneActive, player.CurMp);
    }

    [Fact]
    public async Task Insufficient_mp_at_hit_aborts_without_damage_hp_cost_or_launch_clamp()
    {
        var (bridge, rec) = NetBridgeRecorder.Create();
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Fineage.Zone.Spawns.SpawnCatalog.LoadDefault(), "elven_starting");
        kit.World.NetBridge = bridge;
        var mob = kit.World.FirstAttackableNpc()!;
        var (s, p) = await kit.EnterAsync(classId: 25, x: mob.X + 100, y: mob.Y, z: mob.Z);
        p.KnownSkills[1177] = 1;
        p.CurMp = 80;
        int mobHp = mob.CurHp;
        int playerHp = p.CurHp;

        Assert.Null(await kit.World.TrySkillUseAsync(s, 1177, mob.ObjectId, CancellationToken.None));
        Assert.NotNull(p.PendingHit);
        int mpAfterInitial = p.CurMp;
        Assert.True(mpAfterInitial < 80);

        p.CurMp = 3;
        kit.World.ResolvePendingHitNow(p);

        Assert.Equal(mobHp, mob.CurHp);
        Assert.Equal(playerHp, p.CurHp);
        Assert.Equal(3, p.CurMp);
        Assert.Null(p.PendingHit);
        Assert.Contains(rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage)),
            args => args[1] is SystemMessageMsg msg && msg.Id == ZoneWorld.SysMsgNotEnoughMp);
    }

    [Fact]
    public async Task Insufficient_launch_mp_skips_hp_consume_on_self_skill()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Fineage.Zone.Spawns.SpawnCatalog.LoadDefault(), "elven_starting");
        var (s, p) = await kit.EnterAsync(classId: 0, x: NetTestKit.ElfX, y: NetTestKit.ElfY, z: NetTestKit.ElfZ);
        p.KnownSkills[8] = 1;
        p.CurMp = 100;
        p.CurHp = 500;
        int hpBefore = p.CurHp;

        Assert.Null(await kit.World.TrySkillUseAsync(s, 8, p.ObjectId, CancellationToken.None));
        Assert.NotNull(p.PendingHit);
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
        var template = game.Skills.Require(1177);
        template.TryLevelData(1, out var levelData);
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