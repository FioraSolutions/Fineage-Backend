using System.Reflection;
using Fineage.Game.Quests;
using Fineage.Game.Skills;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// BE-9 (#1426): Mobius beginCast consumable destroy failure after initial MP + reuse (Creature.java @ e4b90cdf).
/// </summary>
[Trait("Category", "Integration")]
public sealed class CastStartConsumableFailTests
{
    const int DeathSpike = 1148;
    const int SummonKatTheCat = 1111;
    const int CursedBone = 2508;
    const int CrystalD = 1458;
    const int Volcano = 1419;
    const int MagicSymbol = 8876;
    const int SpellForce = 5105;
    const int MobId = 9_200_888;

    static SpawnCatalog Map(int mobX, int mobY) =>
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["consumable-fail"] = new("consumable-fail", true,
            [
                new SpawnNpcDefinition(MobId, 90000 + 1, "Gremlin", mobX, mobY, NetTestKit.ElfZ, 0, true, 500_000, 1f, 1f, 60, 0, "", "Monster",
                    Level: 1, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, ClanHelpRange: 0, Clans: [],
                    Lethalable: true)
            ])
        });

    static int SelfStatusMpCount(NetBridgeRecorder rec) =>
        rec.Of(nameof(IWorldEventPublisher.FanoutStatusUpdate)).Count(c =>
            c[0] is IReadOnlyList<int> audience && audience.Count == 1
            && c[1] is StatusUpdateMsg su && su.ObjectId == (int)audience[0]
            && su.AttributeIds.Contains(InterludeStatus.CurMp));

    [Fact]
    public async Task CastMobiusAttack_race_keeps_initial_mp_reuse_and_one_self_status_update()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Map(NetTestKit.ElfX + 300, NetTestKit.ElfY), "consumable-fail");
        var (session, player) = await kit.EnterAsync(classId: 25, race: 1, level: 70);
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        player.KnownSkills[DeathSpike] = 1;
        player.CurMp = player.MaxMp = 5000;
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);

        var template = kit.World.Game.Skills.Find(DeathSpike);
        var levelData = template.LevelData(1);
        Assert.True(SkillCombatCatalog.LoadDefault().TryGet(DeathSpike, out var combat));
        long now = kit.Now.ToUnixTimeMilliseconds();

        // Pre-check passed with a bone; bag is empty before beginCast consumable destroy (race).
        player.Inventory!.Add(CursedBone, 1);
        Assert.True(player.Inventory.CountOf(CursedBone) >= 1);
        EmptyItemStack(player, CursedBone);

        string? err = InvokeCastMobiusAttack(kit.World, session, player, MobId, DeathSpike, 1, combat!, template, levelData, now);
        Assert.Equal(SkillProtocol.ItemConsume, err);
        Assert.True(player.CurMp < 5000, "initial MP must stay spent");
        Assert.True(player.SkillReuseUntilMs.GetValueOrDefault(DeathSpike) > now, "reuse must stay booked");
        Assert.Null(player.PendingHit);
        Assert.Equal(0, player.CastingUntilMs);
        Assert.Equal(1, SelfStatusMpCount(rec));
        Assert.DoesNotContain(rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillUse)), _ => true);
        Assert.Single(rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillCanceled)));

        rec.Calls.Clear();
        player.CurMp = player.MaxMp;
        player.SkillReuseUntilMs.Remove(DeathSpike);
        player.Inventory!.Add(CursedBone, 5);
        Assert.Null(await kit.World.TrySkillUseAsync(session, DeathSpike, MobId, CancellationToken.None));
    }

    [Fact]
    public async Task CastMobiusAttack_without_initial_mp_deducts_nothing_on_consumable_fail()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Map(NetTestKit.ElfX + 300, NetTestKit.ElfY), "consumable-fail");
        var (session, player) = await kit.EnterAsync(classId: 25, race: 1, level: 70);
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        player.KnownSkills[DeathSpike] = 1;
        player.CurMp = player.MaxMp = 200;
        int mpBefore = player.CurMp;
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);

        var template = kit.World.Game.Skills.Find(DeathSpike);
        var levelData = template.LevelData(1);
        Assert.True(SkillCombatCatalog.LoadDefault().TryGet(DeathSpike, out var baseCombat));
        int[] zeroInitial = Enumerable.Repeat(0, baseCombat.Levels).ToArray();
        var combat = new SkillCombatData(
            baseCombat.SkillId,
            baseCombat.Name,
            baseCombat.Levels,
            baseCombat.Kind,
            baseCombat.Magic,
            baseCombat.Power,
            baseCombat.MpConsume,
            zeroInitial,
            baseCombat.ReuseDelayMs,
            baseCombat.CastRange,
            baseCombat.BaseCritRate)
        {
            Blow = baseCombat.Blow,
            BlowChance = baseCombat.BlowChance,
            FullLethal = baseCombat.FullLethal,
            HalfLethal = baseCombat.HalfLethal,
            MagicLevel = baseCombat.MagicLevel,
            UsingKinds = baseCombat.UsingKinds,
            EffectRange = baseCombat.EffectRange,
            OverHit = baseCombat.OverHit
        };
        long now = kit.Now.ToUnixTimeMilliseconds();
        player.Inventory!.Add(CursedBone, 1);
        EmptyItemStack(player, CursedBone);

        string? err = InvokeCastMobiusAttack(kit.World, session, player, MobId, DeathSpike, 1, combat, template, levelData, now);
        Assert.Equal(SkillProtocol.ItemConsume, err);
        Assert.Equal(mpBefore, player.CurMp);
        Assert.Equal(1, SelfStatusMpCount(rec));
    }

    [Fact]
    public async Task ScheduleEffect_path_keeps_mp_and_fans_cancel_when_consumable_destroy_fails()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Map(NetTestKit.ElfX + 400, NetTestKit.ElfY), "consumable-fail");
        var (session, player) = await kit.EnterAsync(classId: 25, race: 1, level: 40);
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        player.KnownSkills[SummonKatTheCat] = 1;
        player.Inventory!.Add(CrystalD, 3);
        player.CurMp = player.MaxMp = 5000;
        var template = kit.World.Game.Skills.Find(SummonKatTheCat);
        var levelData = template.LevelData(1);
        long now = kit.Now.ToUnixTimeMilliseconds();
        int mpBeforePay = player.CurMp;
        _ = kit.World.PaySkillCost(player, template, levelData);
        Assert.True(player.CurMp < mpBeforePay);
        int mpAfterPay = player.CurMp;
        player.CastingUntilMs = now + 15_000;
        player.SkillReuseUntilMs[SummonKatTheCat] = now + 5000;
        EmptyItemStack(player, CrystalD);

        InvokeScheduleEffect(kit.World, player, player, template, 1, now, 1000);

        Assert.Equal(0, player.CastingUntilMs);
        Assert.Null(player.PendingHit);
        Assert.Equal(mpAfterPay, player.CurMp);
        Assert.Equal(1, SelfStatusMpCount(rec));
        Assert.Single(rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillCanceled)));
    }

    [Fact]
    public async Task Channel_path_keeps_mp_on_consumable_fail_after_pay()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Map(NetTestKit.ElfX + 300, NetTestKit.ElfY), "consumable-fail");
        var (session, player) = await kit.EnterAsync(classId: 25, race: 1, level: 80);
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        player.KnownSkills[Volcano] = 1;
        player.CurMp = player.MaxMp = 5000;
        long now = kit.Now.ToUnixTimeMilliseconds();
        player.Abnormals.Add(new ZoneAbnormalEntry
        {
            Id = SpellForce,
            Value = 3,
            SkillLevel = 3,
            Slot = "MAGICAL_STANCE",
            ExpiresAtUnixMs = now + 15_000
        });
        var template = kit.World.Game.Skills.Find(Volcano);
        var levelData = template.LevelData(1);
        player.Inventory!.Add(MagicSymbol, 1);
        int mpFull = player.CurMp;
        player.CastingUntilMs = now + 30_000;
        _ = kit.World.PaySkillCost(player, template, levelData);
        Assert.True(player.CurMp < mpFull);
        player.SkillReuseUntilMs[Volcano] = now + 5000;
        EmptyItemStack(player, MagicSymbol);

        var arm = typeof(ZoneWorld).GetMethod("ArmCastResources", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Assert.False((bool)arm.Invoke(kit.World, [session, player, template, levelData])!);
        var fail = typeof(ZoneWorld).GetMethod("FailCastStartAfterMobiusEconomy", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Assert.Equal(SkillProtocol.ItemConsume, fail.Invoke(kit.World, [session, player, true]));

        Assert.Equal(0, player.CastingUntilMs);
        Assert.Equal(0, player.ChannelUntilMs);
        Assert.Equal(1, SelfStatusMpCount(rec));
        Assert.DoesNotContain(rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillUse)), _ => true);
        Assert.Single(rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillCanceled)));
    }

    static void EmptyItemStack(ZoneEntity player, int itemId)
    {
        var inv = player.Inventory!;
        var touches = new List<BagTouch>();
        while (inv.CountOf(itemId) > 0)
        {
            int take = Math.Min(inv.CountOf(itemId), 1);
            Assert.True(inv.TryTake(itemId, take, touches));
        }
    }

    static string? InvokeCastMobiusAttack(ZoneWorld world, ZoneSession session, ZoneEntity player, int targetId, int skillId, int level,
        SkillCombatData combat, SkillDefinition template, SkillLevelData levelData, long now)
    {
        world.TryGetEntityById(targetId, out var target);
        var method = typeof(ZoneWorld).GetMethod("CastMobiusAttack", BindingFlags.Instance | BindingFlags.NonPublic)!;
        return (string?)method.Invoke(world, [session, player, target, skillId, level, combat, template, levelData, now]);
    }

    static void NoopDeferredEffect(ZoneEntity _, long __) { }

    static void InvokeScheduleEffect(ZoneWorld world, ZoneEntity player, ZoneEntity target, SkillDefinition template, int level, long now,
        int hitTimeMs)
    {
        var effectType = typeof(ZoneWorld).GetNestedType("DeferredEffect", BindingFlags.NonPublic)!;
        var effect = Delegate.CreateDelegate(effectType, typeof(CastStartConsumableFailTests).GetMethod(
            nameof(NoopDeferredEffect), BindingFlags.Static | BindingFlags.NonPublic)!);
        var method = typeof(ZoneWorld).GetMethod("ScheduleEffect", BindingFlags.Instance | BindingFlags.NonPublic)!;
        method.Invoke(world, [player, target, template, level, now, hitTimeMs, effect, false]);
    }
}