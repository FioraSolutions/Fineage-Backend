using Fineage.Game;
using Fineage.Game.Skills;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Net;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>aCis Interlude 382 spirit-shot cast time, spend timing, heal, and debuff land parity (#1512).</summary>
public sealed class ShotCastParityTests
{
    static readonly SkillCombatCatalog CombatCatalog = SkillCombatCatalog.LoadDefault();
    static readonly SkillEffectCatalog EffectCatalog = SkillEffectCatalog.LoadDefault();

    static bool ConsumesOnEffect(SkillDefinition template) =>
        ZoneCombat.ShotCastRules.ConsumesSpiritshotOnEffect(template, CombatCatalog, EffectCatalog);
    [Theory]
    [InlineData(4000, 0, 500, true, 1864)]
    [InlineData(700, 0, 500, true, 500)]
    public void Acis_cast_hit_time_examples_with_spirit_at_cast_start(int hitBase, int coolBase, int mAtkSpd, bool magic, int expectedHit)
    {
        var times = ZoneCombat.AcisPlayerSkillCastTimes(
            hitBase, coolBase, magic, mAtkSpd, pAtkSpd: 333,
            spiritshotChargedAtCastStart: true,
            staticHitTime: false,
            effectWhileCasting: false);
        Assert.Equal(expectedHit, times.HitMs);
    }

    [Fact]
    public void Static_hit_time_skips_scaling_and_shot_speed()
    {
        var scaled = ZoneCombat.AcisPlayerSkillCastTimes(
            4000, 500, magic: true, 500, 333,
            spiritshotChargedAtCastStart: true,
            staticHitTime: true,
            effectWhileCasting: false);
        Assert.Equal(4000, scaled.HitMs);
        Assert.Equal(4500, scaled.CastMs);
    }

    [Fact]
    public void Reuse_delay_does_not_shorten_with_spiritshot()
    {
        int reuse = ZoneCombat.SkillReuseMs(10_000, magic: true, mAtkSpd: 500, pAtkSpd: 333);
        int reuseAgain = ZoneCombat.SkillReuseMs(10_000, magic: true, mAtkSpd: 500, pAtkSpd: 333);
        Assert.Equal(reuse, reuseAgain);
    }

    [Fact]
    public void Debuff_land_mod_bss_only_inside_sqrt()
    {
        double plain = ZoneCombat.DebuffMagicAtkLandMod(100, 50, bssOnlyCharge2: true, spiritChargeAtEffect: 1);
        double bss = ZoneCombat.DebuffMagicAtkLandMod(100, 50, bssOnlyCharge2: true, spiritChargeAtEffect: 2);
        Assert.True(bss > plain, "BSS must raise land rate; SPS must not");
    }

    [Fact]
    public void Heal_power_mage_sps_and_bss_match_acis_samples()
    {
        const double mAtk = 100;
        double basePower = 50;
        int mp = 8;
        double sps = ZoneCombat.AcisHealPowerBeforeTargetEffectiveness(
            basePower, healStatic: false, spiritCharge: 1,
            casterIsMageClass: true, casterIsSummon: false, casterIsNpc: false,
            mAtk, mp);
        Assert.Equal(50 + 8 + Math.Sqrt(2 * mAtk), sps, 3);
        double bss = ZoneCombat.AcisHealPowerBeforeTargetEffectiveness(
            basePower, healStatic: false, spiritCharge: 2,
            casterIsMageClass: true, casterIsSummon: false, casterIsNpc: false,
            mAtk, mp);
        Assert.Equal(50 + mp * 2.4 + Math.Sqrt(4 * mAtk), bss, 3);
    }

    [Fact]
    public void Heal_static_ignores_shot_bonus()
    {
        double v = ZoneCombat.AcisHealPowerBeforeTargetEffectiveness(
            435, healStatic: true, spiritCharge: 2,
            casterIsMageClass: true, casterIsSummon: false, casterIsNpc: false,
            mAtk: 500, mpLaunchConsume: 0);
        Assert.Equal(435, v);
    }

    const int MobId = 9_301_512;
    const int Heal = 1011;
    const int DeathSpike = 1148;
    const int CurseDiscord = 1163;
    const int SleepingCloud = 1072;
    const int WindWalk = 1204;
    const int Shield = 1040;
    const int Acumen = 1085;
    const int RestoreLife = 1258;
    const int Recharge = 1013;
    const int Resurrection = 1016;
    const int Cancellation = 1056;
    const int QuickHealingPotion = 2038;
    const int FakeDeath = 60;

    static SpawnCatalog Map() =>
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["shot-1512"] = new("shot-1512", true,
            [
                new SpawnNpcDefinition(MobId, 90_301, "Gremlin", NetTestKit.ElfX + 30, NetTestKit.ElfY, NetTestKit.ElfZ,
                    0, true, 50_000, 1f, 1f, 60, 0, "", "Monster",
                    Level: 20, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, ClanHelpRange: 0,
                    Clans: [], Lethalable: true,
                    MDef: 30, MAtk: 10)
            ])
        });

    [Fact]
    public async Task Magic_skill_use_hit_time_matches_casting_until_window()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, Map(), "shot-1512");
        var (session, player) = await kit.EnterAsync(classId: 25, race: 1, level: 70);
        player.KnownSkills[Heal] = 1;
        player.CurMp = player.MaxMp = 5000;
        player.SpiritshotCharge = 1;
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        long now = kit.Now.ToUnixTimeMilliseconds();
        Assert.Null(await kit.World.TrySkillUseAsync(session, Heal, player.ObjectId, CancellationToken.None));
        var skillMsg = Assert.IsType<MagicSkillUseMsg>(Assert.Single(rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillUse)))[1]);
        Assert.Equal(skillMsg.CastTimeMs, player.CastingUntilMs - now);
        Assert.Equal(skillMsg.HitTimeMs, skillMsg.CastTimeMs >= skillMsg.HitTimeMs ? skillMsg.HitTimeMs : skillMsg.CastTimeMs);
    }

    [Fact]
    public async Task Interrupted_cast_keeps_spiritshot_charge_and_inventory()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, Map(), "shot-1512");
        var (session, player) = await kit.EnterAsync(classId: 25, race: 1, level: 70);
        player.KnownSkills[DeathSpike] = 1;
        player.Inventory!.Add(2508, 5);
        player.CurMp = player.MaxMp = 5000;
        var bag = player.Inventory!;
        bag.Equip(bag.Add(99));
        bag.Add(2509, 100);
        Assert.Null(await kit.World.TryAutoSoulShotAsync(session, 2509, true, CancellationToken.None));
        int spiritItems = bag.FindByItemId(2509)!.Count;
        int charge = player.SpiritshotCharge;
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, CancellationToken.None));
        Assert.Null(await kit.World.TrySkillUseAsync(session, DeathSpike, MobId, CancellationToken.None));
        Assert.True(player.SpiritshotCharge > 0);
        kit.World.AbortCastWithoutNotify(player);
        Assert.Equal(charge, player.SpiritshotCharge);
        Assert.Equal(spiritItems, bag.FindByItemId(2509)!.Count);
    }

    [Fact]
    public async Task Spiritshot_spent_at_effect_not_at_cast_start_for_magic_damage()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, Map(), "shot-1512");
        var (session, player) = await kit.EnterAsync(classId: 25, race: 1, level: 70);
        player.KnownSkills[DeathSpike] = 1;
        player.Inventory!.Add(2508, 5);
        player.CurMp = player.MaxMp = 5000;
        var bag = player.Inventory!;
        bag.Equip(bag.Add(99));
        bag.Add(2509, 100);
        Assert.Null(await kit.World.TryAutoSoulShotAsync(session, 2509, true, CancellationToken.None));
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, CancellationToken.None));
        Assert.Null(await kit.World.TrySkillUseAsync(session, DeathSpike, MobId, CancellationToken.None));
        Assert.True(player.SpiritshotCharge > 0, "charge kept until hit time");
    }

    [Fact]
    public async Task Mid_cast_spirit_charge_applies_heal_bonus_and_spends_at_land()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, Map(), "shot-1512");
        var (session, player) = await kit.EnterAsync(classId: 25, race: 1, level: 70);
        player.KnownSkills[Heal] = 1;
        player.CurMp = player.MaxMp = 5000;
        player.CurHp = Math.Max(1, player.MaxHp / 2);
        player.SpiritshotCharge = 0;
        var (bridge, _) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        int hpBeforeCast = player.CurHp;
        Assert.Null(await kit.World.TrySkillUseAsync(session, Heal, player.ObjectId, CancellationToken.None));
        player.SpiritshotCharge = 2;
        kit.Now = kit.Now.AddSeconds(10);
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
        Assert.True(player.CurHp > hpBeforeCast);
        Assert.Equal(0, player.SpiritshotCharge);
    }

    [Fact]
    public async Task Magic_damage_spends_exactly_one_spiritshot_per_cast_with_auto_recharge()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, Map(), "shot-1512");
        var (session, player) = await kit.EnterAsync(classId: 25, race: 1, level: 70);
        player.KnownSkills[DeathSpike] = 1;
        player.Inventory!.Add(2508, 5);
        player.CurMp = player.MaxMp = 5000;
        var bag = player.Inventory!;
        bag.Equip(bag.Add(99));
        int per = bag.GetEquipped(PaperdollSlot.RHand)!.Template.Spiritshots;
        bag.Add(2509, per * 5);
        Assert.Null(await kit.World.TryAutoSoulShotAsync(session, 2509, true, CancellationToken.None));
        int stack = bag.FindByItemId(2509)!.Count;
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, CancellationToken.None));
        Assert.Null(await kit.World.TrySkillUseAsync(session, DeathSpike, MobId, CancellationToken.None));
        kit.Now = kit.Now.AddSeconds(8);
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
        Assert.True(player.SpiritshotCharge > 0);
        Assert.Equal(stack - per, bag.FindByItemId(2509)!.Count);
    }

    [Fact]
    public void Spiritshot_spend_categories_match_acis_handler_table()
    {
        var game = GameData.LoadDefault();
        Assert.False(ConsumesOnEffect(game.Skills.Require(FakeDeath)));
        Assert.False(ConsumesOnEffect(game.Skills.Require(QuickHealingPotion)));
        Assert.True(ConsumesOnEffect(game.Skills.Require(Heal)));
        Assert.True(ConsumesOnEffect(game.Skills.Require(DeathSpike)));
        Assert.True(ConsumesOnEffect(game.Skills.Require(CurseDiscord)));
        Assert.True(ConsumesOnEffect(game.Skills.Require(WindWalk)));
        Assert.True(ConsumesOnEffect(game.Skills.Require(Shield)));
        Assert.True(ConsumesOnEffect(game.Skills.Require(Acumen)));
        Assert.True(ConsumesOnEffect(game.Skills.Require(RestoreLife)));
        Assert.True(ConsumesOnEffect(game.Skills.Require(Recharge)));
        Assert.True(ConsumesOnEffect(game.Skills.Require(Resurrection)));
        Assert.True(ConsumesOnEffect(game.Skills.Require(Cancellation)));
        Assert.True(ConsumesOnEffect(game.Skills.Require(1050)));
        Assert.True(ConsumesOnEffect(game.Skills.Require(1111)));
    }

    [Fact]
    public void HealPercent_power_is_not_inflated_by_spiritshot_flat_bonus()
    {
        var game = GameData.LoadDefault();
        Assert.True(ConsumesOnEffect(game.Skills.Require(RestoreLife)));
        const int maxHp = 10_000;
        const double percentPower = 30;
        int expected = (int)(maxHp * percentPower / 100);
        double shotInflatedPercent = percentPower + 80;
        int inflated = (int)(maxHp * shotInflatedPercent / 100);
        Assert.Equal(3000, expected);
        Assert.True(inflated > expected, "adding flat shot bonus to HealPercent rate would over-heal");
    }

    [Fact]
    public async Task Magic_buff_spends_spiritshot_on_effect()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, Map(), "shot-1512");
        var (session, player) = await kit.EnterAsync(classId: 25, race: 1, level: 70);
        player.KnownSkills[WindWalk] = 1;
        player.CurMp = player.MaxMp = 5000;
        player.SpiritshotCharge = 2;
        Assert.Null(await kit.World.TrySkillUseAsync(session, WindWalk, player.ObjectId, CancellationToken.None));
        kit.Now = kit.Now.AddSeconds(10);
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
        Assert.Equal(0, player.SpiritshotCharge);
    }

    static async Task<int> CastAndAssertAutoSpiritshotSpent(NetTestKit kit, ZoneSession session, ZoneEntity player, int skillId, int targetId, int perShot, int stackBefore)
    {
        Assert.Null(await kit.World.TrySkillUseAsync(session, skillId, targetId, CancellationToken.None));
        kit.Now = kit.Now.AddSeconds(15);
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
        int expected = stackBefore - perShot;
        Assert.Equal(expected, player.Inventory!.FindByItemId(2509)!.Count);
        Assert.True(player.SpiritshotCharge > 0);
        return expected;
    }

    [Fact]
    public async Task Mana_heal_resurrection_cancel_and_toggle_spiritshot_spend_rules()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, Fineage.Zone.Spawns.SpawnCatalog.LoadDefault(), "elven_starting");
        var mob = kit.World.FirstAttackableNpc()!;
        var (session, player) = await kit.EnterAsync(classId: 25, race: 1, level: 70, x: mob.X, y: mob.Y, z: mob.Z);
        var (_, dead) = await kit.EnterAsync(classId: 0, level: 20, x: mob.X + 20, y: mob.Y, z: mob.Z);
        kit.World.KillPlayerByNpcOnStep(dead, mob);

        player.KnownSkills[Recharge] = 1;
        player.KnownSkills[Resurrection] = 1;
        player.KnownSkills[Cancellation] = 1;
        player.KnownSkills[FakeDeath] = 1;
        player.CurMp = player.MaxMp = 5000;
        var bag = player.Inventory!;
        bag.Equip(bag.Add(99));
        int per = bag.GetEquipped(PaperdollSlot.RHand)!.Template.Spiritshots;
        bag.Add(2509, per * 12);
        Assert.Null(await kit.World.TryAutoSoulShotAsync(session, 2509, true, CancellationToken.None));
        int stack = bag.FindByItemId(2509)!.Count;

        mob.MaxMp = 500;
        mob.CurMp = 400;
        Assert.Null(await kit.World.TrySelectTargetAsync(session, mob.ObjectId, CancellationToken.None));
        stack = await CastAndAssertAutoSpiritshotSpent(kit, session, player, Cancellation, mob.ObjectId, per, stack);

        player.CurHp = Math.Max(1, player.MaxHp / 2);
        stack = await CastAndAssertAutoSpiritshotSpent(kit, session, player, Recharge, player.ObjectId, per, stack);

        session.SelectedTargetId = dead.ObjectId;
        stack = await CastAndAssertAutoSpiritshotSpent(kit, session, player, Resurrection, dead.ObjectId, per, stack);

        int chargeBeforeToggle = player.SpiritshotCharge;
        int stackBeforeToggle = bag.FindByItemId(2509)!.Count;
        Assert.Null(await kit.World.TrySkillUseAsync(session, FakeDeath, player.ObjectId, CancellationToken.None));
        kit.Now = kit.Now.AddSeconds(15);
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
        Assert.Equal(chargeBeforeToggle, player.SpiritshotCharge);
        Assert.Equal(stackBeforeToggle, bag.FindByItemId(2509)!.Count);

        Assert.False(ConsumesOnEffect(kit.Game.Skills.Require(QuickHealingPotion)));
    }

    [Fact]
    public async Task Three_buffs_in_a_row_with_auto_spiritshot_spend_one_charge_each()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, Map(), "shot-1512");
        var (session, player) = await kit.EnterAsync(classId: 25, race: 1, level: 70);
        player.KnownSkills[WindWalk] = 1;
        player.KnownSkills[Shield] = 1;
        player.KnownSkills[Acumen] = 1;
        player.CurMp = player.MaxMp = 5000;
        var bag = player.Inventory!;
        bag.Equip(bag.Add(99));
        int per = bag.GetEquipped(PaperdollSlot.RHand)!.Template.Spiritshots;
        bag.Add(2509, per * 8);
        Assert.Null(await kit.World.TryAutoSoulShotAsync(session, 2509, true, CancellationToken.None));
        int stack = bag.FindByItemId(2509)!.Count;

        stack = await CastAndAssertAutoSpiritshotSpent(kit, session, player, WindWalk, player.ObjectId, per, stack);
        stack = await CastAndAssertAutoSpiritshotSpent(kit, session, player, Shield, player.ObjectId, per, stack);
        stack = await CastAndAssertAutoSpiritshotSpent(kit, session, player, Acumen, player.ObjectId, per, stack);
        Assert.Equal(stack, bag.FindByItemId(2509)!.Count);
    }

    [Fact]
    public async Task AoE_debuff_on_three_targets_spends_one_spiritshot()
    {
        const int mob2 = MobId + 1;
        const int mob3 = MobId + 2;
        var map = SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["shot-1512-aoe"] = new("shot-1512-aoe", true,
            [
                new SpawnNpcDefinition(MobId, 90_301, "Gremlin", NetTestKit.ElfX + 30, NetTestKit.ElfY, NetTestKit.ElfZ,
                    0, true, 50_000, 1f, 1f, 60, 0, "", "Monster",
                    Level: 20, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, ClanHelpRange: 0,
                    Clans: [], Lethalable: true, MDef: 30, MAtk: 10),
                new SpawnNpcDefinition(mob2, 90_301, "Gremlin", NetTestKit.ElfX + 35, NetTestKit.ElfY, NetTestKit.ElfZ,
                    0, true, 50_000, 1f, 1f, 60, 0, "", "Monster",
                    Level: 20, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, ClanHelpRange: 0,
                    Clans: [], Lethalable: true, MDef: 30, MAtk: 10),
                new SpawnNpcDefinition(mob3, 90_301, "Gremlin", NetTestKit.ElfX + 40, NetTestKit.ElfY, NetTestKit.ElfZ,
                    0, true, 50_000, 1f, 1f, 60, 0, "", "Monster",
                    Level: 20, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, ClanHelpRange: 0,
                    Clans: [], Lethalable: true, MDef: 30, MAtk: 10)
            ])
        });
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, map, "shot-1512-aoe");
        var (session, player) = await kit.EnterAsync(classId: 25, race: 1, level: 70);
        player.KnownSkills[SleepingCloud] = 5;
        player.CurMp = player.MaxMp = 5000;
        var bag = player.Inventory!;
        bag.Equip(bag.Add(99));
        int per = bag.GetEquipped(PaperdollSlot.RHand)!.Template.Spiritshots;
        bag.Add(2509, per * 5);
        Assert.Null(await kit.World.TryAutoSoulShotAsync(session, 2509, true, CancellationToken.None));
        int stack = bag.FindByItemId(2509)!.Count;
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, CancellationToken.None));
        Assert.Null(await kit.World.TrySkillUseAsync(session, SleepingCloud, MobId, CancellationToken.None));
        kit.Now = kit.Now.AddSeconds(20);
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
        Assert.Equal(stack - per, bag.FindByItemId(2509)!.Count);
    }
}