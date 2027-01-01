using Fineage.Game;
using Fineage.Zone.Combat;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Mobius-named combat stats (pAtkRange, maxHp, sDef, pReuse, reflectDam, skillCritical, …)
/// fold through the general pipeline — no per-skill special cases.
/// </summary>
public sealed class ZoneStatPipelineTests
{
    static (ZoneWorld World, ZoneEntity Player, PlayerInventory Bag) Fighter(int level = 1)
    {
        var game = GameData.LoadDefault();
        var bag = new PlayerInventory(game.Items);
        var player = new ZoneEntity
        {
            ObjectId = 1,
            Kind = ZoneEntityKind.Player,
            ClassId = 0,
            Level = level,
            Inventory = bag,
            MaxHp = 500,
            CurHp = 500,
            MaxMp = 200,
            CurMp = 200,
            Heading = 0
        };
        var world = TestZoneWorld.Own(new ZoneWorld(loadTestCombat: LoadTestCombatSettings.Disabled, expertisePenalty: true, trainerSpLearn: true, adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));
        world.PlaceEntity(player);
        return (world, player, bag);
    }

    [Fact]
    public void Catalogs_carry_mobius_named_funcs()
    {
        var passives = SkillStatEffectCatalog.LoadPassives();
        Assert.True(passives.TryGet(113, out var longShot));
        Assert.Equal(CombatStat.PAtkRange, longShot.Funcs[0].Stat);
        Assert.Equal(new[] { "BOW" }, longShot.Funcs[0].Using);
        Assert.Equal(200, longShot.Funcs[0].ValueAt(1));
        Assert.Equal(400, longShot.Funcs[0].ValueAt(2));

        Assert.True(passives.TryGet(211, out var boostHp));
        Assert.Equal(CombatStat.MaxHp, boostHp.Funcs[0].Stat);
        Assert.Equal(60, boostHp.Funcs[0].ValueAt(1));
        Assert.Equal(480, boostHp.Funcs[0].ValueAt(10));

        Assert.True(passives.TryGet(290, out var frenzy));
        Assert.Equal(30, frenzy.Funcs[0].HpBelowPercent);
        Assert.True(passives.TryGet(330, out var mastery));
        Assert.Equal(2, mastery.Funcs[0].ValueAt(1));

        var stats = SkillStatEffectCatalog.LoadDefault();
        Assert.True(stats.TryGet(86, out var reflect));
        Assert.Equal(CombatStat.ReflectDam, reflect.Funcs[0].Stat);
        Assert.Equal(10, reflect.Funcs[0].ValueAt(1));
        Assert.True(stats.TryGet(318, out var aegis));
        Assert.Contains(aegis.Funcs, f => f.Stat == CombatStat.SDef && f.Op == 'm' && f.ValueAt(1) == 0.6);
        Assert.Contains(aegis.Funcs, f => f.Stat == CombatStat.ShieldDefAngle && f.Op == '=' && f.ValueAt(1) == 360);
        Assert.True(stats.TryGet(416, out var blessing));
        Assert.Equal(0.9, blessing.Funcs[0].ValueAt(1));
        Assert.True(stats.TryGet(415, out var spirit));
        Assert.Equal(CombatStat.PhysicalMpConsumeRate, spirit.Funcs[0].Stat);

        Assert.True(passives.TryGet(316, out var aegisPassive));
        Assert.Contains(aegisPassive.Funcs, f => f.Stat == CombatStat.ShieldDefAngle && f.Op == '=' && f.ValueAt(1) == 360);
        Assert.True(passives.TryGet(428, out var rhythm));
        Assert.Equal(CombatStat.DanceMpConsumeRate, rhythm.Funcs[0].Stat);
        Assert.Equal(0.9, rhythm.Funcs[0].ValueAt(1));
        Assert.True(stats.TryGet(1078, out var concentration));
        Assert.Equal(CombatStat.Cancel, concentration.Funcs[0].Stat);
        Assert.Equal('s', concentration.Funcs[0].Op);
        Assert.Equal(18, concentration.Funcs[0].ValueAt(1));
        Assert.True(stats.TryGet(306, out var flame));
        Assert.Equal(CombatStat.FireRes, flame.Funcs[0].Stat);
        Assert.True(stats.TryGet(1262, out var transfer));
        Assert.Equal(CombatStat.TransDam, transfer.Funcs[0].Stat);
        Assert.Equal(50, transfer.Funcs[0].ValueAt(5));
        Assert.True(passives.TryGet(294, out var sense));
        Assert.Equal(CombatStat.Accuracy, sense.Funcs[0].Stat);
        Assert.Equal(3, sense.Funcs[0].ValueAt(1));
        Assert.True(stats.TryGet(311, out var protection));
        Assert.Equal(CombatStat.DamageZoneVuln, protection.Funcs[0].Stat);
        // aCis 311 Dance of Protection: <addMul stat="damageZoneVuln" val="30"/> (0300-0399.xml:332).
        Assert.Equal('p', protection.Funcs[0].Op);
        Assert.Equal(30, protection.Funcs[0].ValueAt(1));
        Assert.True(passives.TryGet(293, out var twoHand));
        Assert.Equal(CombatStat.PAtk, twoHand.Funcs[0].Stat);
        // aCis 293: <using kind="BIGSWORD,BIGBLUNT"/> (0200-0299.xml:1595–1598), not 1h SWORD/BLUNT.
        Assert.Equal(new[] { "BIGSWORD", "BIGBLUNT" }, twoHand.Funcs[0].Using);
        Assert.Null(twoHand.Funcs[0].UsingSlot);
        Assert.Equal(4.5, twoHand.Funcs[0].ValueAt(1));
        Assert.True(passives.TryGet(295, out var ironBody));
        // aCis 295 Iron Body: mul stat fall 0.6 (0200-0299.xml:1617–1618), not damage-zone vuln.
        Assert.Equal(CombatStat.Fall, ironBody.Funcs[0].Stat);
        Assert.Equal(0.6, ironBody.Funcs[0].ValueAt(1));
        Assert.True(stats.TryGet(423, out var infernal));
        // aCis 423 Infernal Form: fireRes addMul then firePower add (0400-0499.xml:598–599).
        Assert.Equal(CombatStat.FireRes, infernal.Funcs[0].Stat);
        Assert.Equal('p', infernal.Funcs[0].Op);
        Assert.Equal(3, infernal.Funcs[0].ValueAt(1));
        Assert.Equal(CombatStat.FirePower, infernal.Funcs[1].Stat);
        Assert.Equal(15, infernal.Funcs[1].ValueAt(1));
        Assert.True(stats.TryGet(94, out var rage));
        Assert.Contains(rage.Funcs, f => f.Using != null && f.Using.Contains("BOW") && f.Using.Contains("DAGGER"));
        Assert.Contains(rage.Funcs, f => f.Stat == CombatStat.PDef && f.Op == 'm' && f.ValueAt(1) == 0.8);
    }

    [Fact]
    public void Two_handed_weapon_mastery_applies_only_to_lrhand_sword_or_blunt()
    {
        var (world, p, bag) = Fighter();
        bag.Equip(bag.Add(1)); // Short Sword, rhand
        ZoneWorld.InvalidatePlayerStatModsCache(p);
        int oneHand = world.PlayerStats(p).PAtk;
        int oneHandAcc = world.PlayerStats(p).Accuracy;
        p.KnownSkills[293] = 1;
        ZoneWorld.InvalidatePlayerStatModsCache(p);
        Assert.Equal(oneHand, world.PlayerStats(p).PAtk);
        Assert.Equal(oneHandAcc, world.PlayerStats(p).Accuracy);

        p.KnownSkills.Remove(293);
        bag.Equip(bag.Add(70)); // Claymore, lrhand
        ZoneWorld.InvalidatePlayerStatModsCache(p);
        var twoHand = world.PlayerStats(p);
        p.KnownSkills[293] = 1;
        ZoneWorld.InvalidatePlayerStatModsCache(p);
        // Skill 293 adds 4.5 P.Atk. Combat keeps the double through Apply, then UserInfo truncates.
        Assert.Equal((int)(twoHand.PAtkPrecise + 4.5), world.PlayerStats(p).PAtk);
        Assert.Equal(twoHand.Accuracy + 3, world.PlayerStats(p).Accuracy);
    }

    [Fact]
    public void Long_shot_adds_bow_range_only_when_a_bow_is_equipped()
    {
        var (world, p, bag) = Fighter();
        int unarmed = world.PlayerStats(p).AttackRange;
        p.KnownSkills[113] = 2;
        ZoneWorld.InvalidatePlayerStatModsCache(p);
        Assert.Equal(unarmed, world.PlayerStats(p).AttackRange);

        bag.Equip(bag.Add(13)); // Short Bow, attackRange 500
        ZoneWorld.InvalidatePlayerStatModsCache(p);
        Assert.Equal(900, world.PlayerStats(p).AttackRange); // 500 + 400

        p.KnownSkills[113] = 1;
        ZoneWorld.InvalidatePlayerStatModsCache(p);
        Assert.Equal(700, world.PlayerStats(p).AttackRange);
    }

    [Fact]
    public void Boost_hp_folds_into_maxima()
    {
        var (world, p, _) = Fighter();
        world.RefreshPlayerMaxima(p, fanout: false);
        int baseHp = p.MaxHp;
        p.KnownSkills[211] = 1;
        ZoneWorld.InvalidatePlayerStatModsCache(p);
        world.RefreshPlayerMaxima(p, fanout: false);
        Assert.Equal(baseHp + 60, p.MaxHp);
    }

    [Fact]
    public void Final_frenzy_applies_only_at_or_below_30_percent_hp()
    {
        var (world, p, _) = Fighter();
        p.MaxHp = 100;
        p.CurHp = 31;
        p.KnownSkills[290] = 1;
        int full = world.PlayerStats(p).PAtk;
        p.CurHp = 30;
        Assert.True(world.PlayerStats(p).PAtk > full);
    }

    [Fact]
    public void Aegis_stance_halves_shield_def_and_covers_all_angles()
    {
        var (world, p, bag) = Fighter();
        bag.Equip(bag.Add(18)); // Leather Shield
        var before = world.PlayerStats(p);
        Assert.True(before.ShieldDef > 0);
        Assert.Equal(0, before.ShieldDefAngle);

        ZoneAbnormals.Apply(p.Abnormals, 318, 1, 1200, 0, 1);
        var aegis = world.PlayerStats(p);
        Assert.Equal((int)(before.ShieldDef * 0.6), aegis.ShieldDef);
        Assert.Equal(360, aegis.ShieldDefAngle);
        Assert.True(ZoneCombat.ShieldArcCovers(0, 0, 0, -100, 0, aegis.ShieldDefAngle));
    }

    [Fact]
    public void Shield_arc_default_is_a_120_degree_front_cone()
    {
        // Heading 0 faces +X. Attacker to the east is in front; to the west is behind.
        Assert.True(ZoneCombat.ShieldArcCovers(0, 0, 0, 100, 0, 0));
        Assert.False(ZoneCombat.ShieldArcCovers(0, 0, 0, -100, 0, 0));
        Assert.True(ZoneCombat.ShieldArcCovers(0, 0, 0, -100, 0, 360));
    }

    [Fact]
    public void Blessing_of_sagittarius_scales_physical_reuse()
    {
        Assert.Equal(2098, ZoneCombat.SkillReuseMs(3000, false, 333, 476));
        Assert.Equal((int)(3000 * 0.9 * 333d / 476), ZoneCombat.SkillReuseMs(3000, false, 333, 476, 0.9));

        var (world, p, _) = Fighter();
        var template = GameData.LoadDefault().Skills.Find(3); // Power Strike, physical
        Assert.NotNull(template);
        int baseReuse = world.SkillReuseMsFor(p, template!, template!.ReuseDelayMsAt(1));
        ZoneAbnormals.Apply(p.Abnormals, 416, 1, 1200, 0, 1);
        int buffed = world.SkillReuseMsFor(p, template, template.ReuseDelayMsAt(1));
        Assert.True(buffed < baseReuse);
        Assert.Equal((int)(baseReuse * 0.9), buffed);
    }

    [Fact]
    public void Spirit_of_sagittarius_scales_physical_mp_cost()
    {
        var (world, p, _) = Fighter();
        var template = GameData.LoadDefault().Skills.Find(3);
        Assert.NotNull(template);
        Assert.Equal(100, world.SkillMpCost(p, template, 100));
        ZoneAbnormals.Apply(p.Abnormals, 415, 1, 1200, 0, 1);
        // aCis 415 lv1: PhysicalMpConsumeRate mul 0.9 (0400-0499.xml #PhysicalMpConsumeRate table).
        Assert.Equal(90, world.SkillMpCost(p, template, 100));
    }

    [Fact]
    public void Reflect_and_absorb_formulas_match_mobius()
    {
        Assert.Equal(20, ZoneCombat.ReflectedDamage(200, 10, 500, attackerBow: false));
        Assert.Equal(0, ZoneCombat.ReflectedDamage(200, 10, 500, attackerBow: true));
        Assert.Equal(50, ZoneCombat.ReflectedDamage(10_000, 20, 50, attackerBow: false));
        Assert.Equal(15, ZoneCombat.AbsorbedDamage(200, 10, 15, attackerBow: false));
        Assert.Equal(0, ZoneCombat.AbsorbedDamage(200, 10, 15, attackerBow: true));
    }

    [Fact]
    public void Skill_mastery_uses_str_for_interlude_value_two()
    {
        var always = new ScriptedRandom(0); // Next(100) == 0, so any chance > 0 lands
        Assert.False(ZoneCombat.RollSkillMastery(always, 0, 1, 2, 2));
        Assert.True(ZoneCombat.RollSkillMastery(always, 2, 1, 2, 99)); // STR path
        Assert.True(ZoneCombat.RollSkillMastery(always, 4, 1, 99, 2)); // INT path
        Assert.False(ZoneCombat.RollSkillMastery(always, 2, 1, 2, 2, isStatic: true));
    }

    [Fact]
    public void Touch_of_life_multiplies_incoming_heal()
    {
        var (world, p, _) = Fighter();
        Assert.Equal(100, world.HealedAmount(p, 100));
        ZoneAbnormals.Apply(p.Abnormals, 341, 1, 1200, 0, 1);
        Assert.Equal(130, world.HealedAmount(p, 100));
    }

    sealed class ScriptedRandom : Random
    {
        readonly int _value;
        public ScriptedRandom(int value) => _value = value;
        public override int Next() => _value;
        public override int Next(int maxValue) => _value;
        public override int Next(int minValue, int maxValue) => _value;
    }
}
