using Fineage.Game;
using Fineage.Game.Services;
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
    static bool ConsumesOnEffect(SkillDefinition template) =>
        ZoneCombat.ShotCastRules.ConsumesSpiritshotOnEffect(template);

    sealed class FixedDebuffRoll(int roll) : Random
    {
        public override int Next(int maxValue) => roll % maxValue;
    }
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
    public async Task Reuse_delay_does_not_shorten_with_spiritshot()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, Map(), "shot-1512");
        var (session, player) = await kit.EnterAsync(classId: 25, race: 1, level: 70);
        player.KnownSkills[Heal] = 1;
        player.CurMp = player.MaxMp = 5000;
        long now = kit.Now.ToUnixTimeMilliseconds();

        player.SpiritshotCharge = 0;
        Assert.Null(await kit.World.TrySkillUseAsync(session, Heal, player.ObjectId, CancellationToken.None));
        long reusePlain = player.SkillReuseUntilMs[Heal] - now;

        kit.Now = kit.Now.AddMilliseconds(reusePlain + 1);
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
        now = kit.Now.ToUnixTimeMilliseconds();
        player.SpiritshotCharge = 2;
        Assert.Null(await kit.World.TrySkillUseAsync(session, Heal, player.ObjectId, CancellationToken.None));
        long reuseWithBss = player.SkillReuseUntilMs[Heal] - now;
        Assert.Equal(reusePlain, reuseWithBss);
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

    [Fact]
    public void Heal_no_shot_still_adds_sqrt_matk()
    {
        const double mAtk = 144;
        double v = ZoneCombat.AcisHealPowerBeforeTargetEffectiveness(
            50, healStatic: false, spiritCharge: 0,
            casterIsMageClass: true, casterIsSummon: false, casterIsNpc: false,
            mAtk, mpLaunchConsume: 8);
        Assert.Equal(50 + Math.Sqrt(mAtk), v, 3);
    }

    [Fact]
    public void Catalog_item_and_potion_heal_skills_stay_matk_static()
    {
        var game = GameData.LoadDefault();
        var path = TeleportCatalog.FindFile("skill-effects.json")
            ?? throw new InvalidOperationException("skill-effects.json not found");
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
        foreach (var skillRow in doc.RootElement.GetProperty("skills").EnumerateArray())
        {
            int skillId = skillRow.GetProperty("skillId").GetInt32();
            bool hasHeal = false;
            foreach (var eff in skillRow.GetProperty("effects").EnumerateArray())
            {
                if (eff.GetProperty("name").GetString()?.Equals("Heal", StringComparison.OrdinalIgnoreCase) == true)
                {
                    hasHeal = true;
                    break;
                }
            }
            if (!hasHeal || game.Skills.Find(skillId) is not { } template)
                continue;
            if (template.MagicType is not (0 or 2))
                continue;
            Assert.True(ZoneCombat.ShotCastRules.IsHealStatic(template),
                $"item/potion heal {template.SkillId} ({template.Name}) must stay M.Atk-static");
        }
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
    const int QuickHealingPotionItem = 1540;
    const int FakeDeath = 60;
    const int PowerStrike = 3;
    const int IceBolt = 1184;
    const int AuraFlare = 1231;
    const int Whirlwind = 36;
    const int GreatSpear = 16;
    const int SoulshotNoGrade = 1835;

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
        int hpBeforeCast = player.CurHp;
        var template = kit.Game.Skills.Require(Heal);
        template.TryLevelData(1, out var levelData);
        double mAtk = kit.World.PlayerStats(player).MAtk;
        int mpLaunch = 8;
        double expectedPower = ZoneCombat.AcisHealPowerBeforeTargetEffectiveness(
            levelData.Power, healStatic: false, spiritCharge: 2,
            casterIsMageClass: true, casterIsSummon: false, casterIsNpc: false,
            mAtk, mpLaunch);
        int expectedHpGain = kit.World.HealedAmount(player, (int)expectedPower);

        Assert.Null(await kit.World.TrySkillUseAsync(session, Heal, player.ObjectId, CancellationToken.None));
        player.SpiritshotCharge = 2;
        kit.Now = kit.Now.AddSeconds(10);
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
        Assert.Equal(hpBeforeCast + expectedHpGain, player.CurHp);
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
    public async Task HealPercent_power_is_not_inflated_by_spiritshot_flat_bonus()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, Map(), "shot-1512");
        var (session, player) = await kit.EnterAsync(classId: 25, race: 1, level: 70);
        player.KnownSkills[RestoreLife] = 1;
        player.CurMp = player.MaxMp = 5000;
        player.CurHp = player.MaxHp / 2;
        player.SpiritshotCharge = 0;
        int hpBefore = player.CurHp;
        Assert.Null(await kit.World.TrySkillUseAsync(session, RestoreLife, player.ObjectId, CancellationToken.None));
        kit.Now = kit.Now.AddSeconds(12);
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
        int plainGain = player.CurHp - hpBefore;

        player.CurHp = player.MaxHp / 2;
        player.SpiritshotCharge = 2;
        hpBefore = player.CurHp;
        kit.Now = kit.Now.AddSeconds(130);
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
        Assert.Null(await kit.World.TrySkillUseAsync(session, RestoreLife, player.ObjectId, CancellationToken.None));
        kit.Now = kit.Now.AddSeconds(12);
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
        int bssGain = player.CurHp - hpBefore;
        Assert.Equal(plainGain, bssGain);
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

    static int GrantItem(ZoneEntity player, int itemId, int count = 1)
    {
        var item = player.Inventory!.Add(itemId, count);
        player.Inventory.DiscardChanges();
        return item.ObjectId;
    }

    [Theory]
    [InlineData(25, true, 0)]
    [InlineData(25, true, 1)]
    [InlineData(25, true, 2)]
    [InlineData(0, false, 0)]
    [InlineData(0, false, 1)]
    [InlineData(0, false, 2)]
    public async Task Heal_amount_matches_acis_for_mage_and_fighter(int classId, bool mage, int spiritAtEffect)
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, Map(), "shot-1512");
        var (session, player) = await kit.EnterAsync(classId: classId, race: 0, level: 70);
        player.KnownSkills[Heal] = 1;
        player.CurMp = player.MaxMp = 5000;
        player.CurHp = Math.Max(1, player.MaxHp / 3);
        player.SpiritshotCharge = 0;
        int hp0 = player.CurHp;
        Assert.Null(await kit.World.TrySkillUseAsync(session, Heal, player.ObjectId, CancellationToken.None));
        player.SpiritshotCharge = spiritAtEffect;
        kit.Now = kit.Now.AddSeconds(10);
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
        var template = kit.Game.Skills.Require(Heal);
        template.TryLevelData(1, out var levelData);
        double mAtk = kit.World.PlayerStats(player).MAtk;
        double expected = ZoneCombat.AcisHealPowerBeforeTargetEffectiveness(
            levelData.Power, healStatic: false, spiritAtEffect, mage, false, false, mAtk, levelData.MpConsume);
        int expectedGain = kit.World.HealedAmount(player, (int)expected);
        Assert.Equal(hp0 + expectedGain, player.CurHp);
    }

    [Fact]
    public async Task Potion_heal_is_unchanged_at_low_and_high_matk()
    {
        const int healAmount = 435;
        async Task<int> GainAtLevel(int level)
        {
            var kit = new NetTestKit(LoadTestCombatSettings.Disabled, Map(), "shot-1512");
            var (session, player) = await kit.EnterAsync(classId: level < 40 ? 0 : 25, race: 0, level: level);
            player.MaxHp = Math.Max(player.MaxHp, healAmount + 500);
            player.CurHp = 200;
            int before = player.CurHp;
            int obj = GrantItem(player, QuickHealingPotionItem);
            Assert.Null(await kit.World.TryUseItemAsync(session, obj, CancellationToken.None));
            return player.CurHp - before;
        }
        int low = await GainAtLevel(5);
        int high = await GainAtLevel(70);
        Assert.True(low > 0 && high > 0);
        Assert.Equal(low, high);
    }

    [Fact]
    public async Task Physical_single_target_spends_exactly_one_soulshot()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, Map(), "shot-1512", combatRandom: new AlwaysHitRandom());
        var (session, player) = await kit.EnterAsync(classId: 0, race: 0, level: 20);
        player.KnownSkills[PowerStrike] = 1;
        player.CurMp = player.MaxMp = 500;
        var bag = player.Inventory!;
        if (bag.GetEquipped(PaperdollSlot.RHand)?.Template.Soulshots is not > 0)
            bag.Equip(bag.Add(219));
        int per = bag.GetEquipped(PaperdollSlot.RHand)!.Template.Soulshots;
        bag.Add(SoulshotNoGrade, per * 4);
        Assert.Null(await kit.World.TryAutoSoulShotAsync(session, SoulshotNoGrade, true, CancellationToken.None));
        Assert.True(player.SoulshotCharged);
        int stack = bag.FindByItemId(SoulshotNoGrade)!.Count;
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, CancellationToken.None));
        Assert.Null(await kit.World.TrySkillUseAsync(session, PowerStrike, MobId, CancellationToken.None));
        kit.World.ResolvePendingHitNow(player);
        Assert.Equal(stack - per, bag.FindByItemId(SoulshotNoGrade)!.Count);
        Assert.True(player.SoulshotCharged, "auto soulshot recharges after the skill hit");
    }

    sealed class AlwaysHitRandom : Random
    {
        public override int Next(int maxValue) => 0;
        public override int Next(int minValue, int maxValue) => minValue;
    }

    [Fact]
    public async Task Physical_aoe_spends_exactly_one_soulshot()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, WarlordAoEMap(), "shot-1512-warlord",
            combatRandom: new AlwaysHitRandom());
        var (session, player) = await kit.EnterAsync(classId: 3, race: 0, level: 60);
        player.KnownSkills[Whirlwind] = 5;
        player.CurMp = player.MaxMp = 5000;
        var bag = player.Inventory!;
        bag.Equip(bag.Add(GreatSpear));
        kit.World.RefreshGearSkills(player);
        int per = bag.GetEquipped(PaperdollSlot.RHand)!.Template.Soulshots;
        bag.Add(SoulshotNoGrade, per * 4);
        Assert.Null(await kit.World.TryAutoSoulShotAsync(session, SoulshotNoGrade, true, CancellationToken.None));
        Assert.True(player.SoulshotCharged);
        int stack = bag.FindByItemId(SoulshotNoGrade)!.Count;
        foreach (int id in new[] { MobId, MobId + 1 })
        {
            Assert.True(kit.World.TryGetEntityById(id, out var mob));
            mob!.MaxHp = mob.CurHp = 80_000;
        }
        Assert.Null(await kit.World.TrySkillUseAsync(session, Whirlwind, 0, CancellationToken.None));
        kit.World.ResolvePendingHitNow(player);
        Assert.Equal(stack - per, bag.FindByItemId(SoulshotNoGrade)!.Count);
        Assert.True(player.SoulshotCharged);
    }

    static SpawnCatalog WarlordAoEMap() =>
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["shot-1512-warlord"] = new("shot-1512-warlord", true,
            [
                new SpawnNpcDefinition(MobId, 90_301, "Gremlin", NetTestKit.ElfX + 50, NetTestKit.ElfY, NetTestKit.ElfZ,
                    0, true, 80_000, 1f, 1f, 60, 0, "", "Monster",
                    Level: 20, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, ClanHelpRange: 0,
                    Clans: [], Lethalable: true, MDef: 30, MAtk: 10),
                new SpawnNpcDefinition(MobId + 1, 90_301, "Gremlin", NetTestKit.ElfX + 50, NetTestKit.ElfY + 40, NetTestKit.ElfZ,
                    0, true, 80_000, 1f, 1f, 60, 0, "", "Monster",
                    Level: 20, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, ClanHelpRange: 0,
                    Clans: [], Lethalable: true, MDef: 30, MAtk: 10)
            ])
        });

    static int MarginalDebuffRoll(ZoneWorld world, ZoneEntity caster, ZoneEntity target, SkillDefinition template,
        SkillLevelData levelData)
    {
        double mAtk = world.PlayerStats(caster).MAtk;
        double mDef = target.MDef > 0 ? target.MDef : target.Level * 30d;
        double mod0 = ZoneCombat.DebuffMagicAtkLandMod(mAtk, mDef, true, 0);
        double mod2 = ZoneCombat.DebuffMagicAtkLandMod(mAtk, mDef, true, 2);
        double chance0 = ZoneCombat.DebuffLandChance(
            template.ActivateRate, template.BasicProperty, levelData.MagicLevel, template.LvlBonusRate,
            target.Level, 0, 1d, mod0);
        double chance2 = ZoneCombat.DebuffLandChance(
            template.ActivateRate, template.BasicProperty, levelData.MagicLevel, template.LvlBonusRate,
            target.Level, 0, 1d, mod2);
        Assert.True(chance2 > chance0 + 0.5, $"BSS must raise land chance (no={chance0}, bss={chance2})");
        int roll = Math.Clamp((int)Math.Ceiling(chance0), 0, 99);
        Assert.True(roll < chance2, $"need marginal roll: ceil(c0)={roll} must be < c2={chance2} (c0={chance0})");
        return roll;
    }

    [Fact]
    public async Task Pure_debuff_bss_raises_land_chance_on_real_cast()
    {
        var template = GameData.LoadDefault().Skills.Require(CurseDiscord);
        template.TryLevelData(1, out var levelData);
        var kitProbe = new NetTestKit(LoadTestCombatSettings.Disabled, Map(), "shot-1512");
        var (_, probe) = await kitProbe.EnterAsync(classId: 25, race: 1, level: 28);
        Assert.True(kitProbe.World.TryGetEntityById(MobId, out var mobProbe));
        mobProbe!.Level = 70;
        int roll = MarginalDebuffRoll(kitProbe.World, probe, mobProbe, template, levelData);
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, Map(), "shot-1512",
            combatRandom: new FixedDebuffRoll(roll));
        var (session, player) = await kit.EnterAsync(classId: 25, race: 1, level: 28);
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        mob!.Level = 70;
        player.KnownSkills[CurseDiscord] = 1;
        player.CurMp = player.MaxMp = 5000;
        player.SpiritshotCharge = 0;
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, CancellationToken.None));
        Assert.Null(await kit.World.TrySkillUseAsync(session, CurseDiscord, MobId, CancellationToken.None));
        kit.World.ResolvePendingHitNow(player);
        Assert.DoesNotContain(mob.Abnormals, a => a.Slot.Equals("DISTRUST", StringComparison.OrdinalIgnoreCase));

        kit = new NetTestKit(LoadTestCombatSettings.Disabled, Map(), "shot-1512",
            combatRandom: new FixedDebuffRoll(roll));
        (session, player) = await kit.EnterAsync(classId: 25, race: 1, level: 28);
        Assert.True(kit.World.TryGetEntityById(MobId, out mob));
        mob!.Level = 70;
        player.KnownSkills[CurseDiscord] = 1;
        player.CurMp = player.MaxMp = 5000;
        player.SpiritshotCharge = 2;
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, CancellationToken.None));
        Assert.Null(await kit.World.TrySkillUseAsync(session, CurseDiscord, MobId, CancellationToken.None));
        kit.World.ResolvePendingHitNow(player);
        Assert.Contains(mob!.Abnormals, a => a.Slot.Equals("DISTRUST", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Damage_debuff_bss_raises_land_chance_on_real_cast()
    {
        var template = GameData.LoadDefault().Skills.Require(IceBolt);
        template.TryLevelData(1, out var levelData);
        var kitProbe = new NetTestKit(LoadTestCombatSettings.Disabled, Map(), "shot-1512");
        var (_, probe) = await kitProbe.EnterAsync(classId: 25, race: 1, level: 28);
        Assert.True(kitProbe.World.TryGetEntityById(MobId, out var mobProbe));
        mobProbe!.MaxHp = mobProbe.CurHp = 50_000;
        mobProbe.Level = 70;
        int roll = MarginalDebuffRoll(kitProbe.World, probe, mobProbe, template, levelData);

        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, Map(), "shot-1512",
            combatRandom: new FixedDebuffRoll(roll));
        var (session, player) = await kit.EnterAsync(classId: 25, race: 1, level: 28);
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        mob!.MaxHp = mob.CurHp = 50_000;
        mob.Level = 70;
        player.KnownSkills[IceBolt] = 1;
        player.CurMp = player.MaxMp = 5000;
        player.SpiritshotCharge = 0;
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, CancellationToken.None));
        Assert.Null(await kit.World.TrySkillUseAsync(session, IceBolt, MobId, CancellationToken.None));
        kit.World.ResolvePendingHitNow(player);
        Assert.DoesNotContain(mob.Abnormals, a => a.Id == IceBolt);

        kit = new NetTestKit(LoadTestCombatSettings.Disabled, Map(), "shot-1512",
            combatRandom: new FixedDebuffRoll(roll));
        (session, player) = await kit.EnterAsync(classId: 25, race: 1, level: 28);
        Assert.True(kit.World.TryGetEntityById(MobId, out mob));
        mob!.MaxHp = mob.CurHp = 50_000;
        mob.Level = 70;
        player.KnownSkills[IceBolt] = 1;
        player.CurMp = player.MaxMp = 5000;
        player.SpiritshotCharge = 2;
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, CancellationToken.None));
        Assert.Null(await kit.World.TrySkillUseAsync(session, IceBolt, MobId, CancellationToken.None));
        kit.World.ResolvePendingHitNow(player);
        Assert.Contains(mob.Abnormals, a => a.Id == IceBolt);
    }
}