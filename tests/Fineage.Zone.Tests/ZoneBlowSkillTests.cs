using Fineage.Game;
using Fineage.Zone.Combat;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>aCis <c>calcBlow</c> / <c>calcLethalHit</c> wired through <see cref="ZoneCombat.RollBlowSkill"/>.</summary>
public sealed class ZoneBlowSkillTests
{
    sealed class Seq(params int[] values) : Random
    {
        int _i;
        public override int Next(int maxValue) => values[_i++ % values.Length] % maxValue;
        public override int Next(int minValue, int maxValue) => minValue + values[_i++ % values.Length] % (maxValue - minValue);
    }

    static BlowSkillInput Input(BlowEffect effect, bool front, bool behind, int dex = 20, CombatStatMods? mods = null) =>
        new(effect, BlowChance: 20, AttackerDex: dex, AttackerBlowMods: mods ?? CombatStatMods.None, front, behind,
            PSkillEvasion: 0, PAtk: 100, PDef: 50, Power: 200, Soulshot: false, RandomPercent: 0, BaseCritRate: 0,
            StrBonus: 1d, ShieldRate: 0, ShieldDef: 0, CritDamageMod: 1d, WeaponTraitBonus: 1d, CritDamageAdd: 0d,
            FullLethal: 1, HalfLethal: 4, MagicLevel: 40, TargetLevel: 40, AttackerLevel: 40, TargetHp: 1000,
            RaidRelated: false, TargetIsDoor: false, TargetNpcId: 0);

    [Fact]
    public void Blow_chance_uses_acis_dex_factor_not_position()
    {
        // 20 × dexFactor(20)=20 → roll 19 lands, 20 fails; position does not change rate.
        Assert.True(ZoneCombat.RollAcisBlow(new Seq(19), 20, 20, CombatStatMods.None));
        Assert.False(ZoneCombat.RollAcisBlow(new Seq(20), 20, 20, CombatStatMods.None));
        Assert.True(ZoneCombat.RollAcisBlow(new Seq(19), 20, 20, CombatStatMods.None));
    }

    [Fact]
    public void Fatal_blow_damage_with_soulshot_and_position()
    {
        var front = ZoneCombat.RollBlowDamage(new Seq(0, 999), BlowEffect.FatalBlow, 100, 50, 200, true, true, false, 0, 0, 1);
        Assert.Equal((int)(77d * (200 + 100 * 1.458) / 50), front.Damage);
        var behind = ZoneCombat.RollBlowDamage(new Seq(0, 999), BlowEffect.FatalBlow, 100, 50, 200, false, false, true, 0, 0, 1);
        Assert.Equal((int)(77d * 300 / 50 * 1.2), behind.Damage);
    }

    [Fact]
    public void Lethal_full_before_half_per_acis_order()
    {
        // full lethal2=1 → threshold 10; half lethal1=4 → threshold 40 on per-mille scale.
        Assert.Equal(ZoneCombat.LethalOutcome.Full,
            ZoneCombat.RollAcisLethalHit(new ScriptedLethal(9, 0), 4, 1, 40, 40, 40, CombatStatMods.None, blocked: false));
        Assert.Equal(ZoneCombat.LethalOutcome.Half,
            ZoneCombat.RollAcisLethalHit(new ScriptedLethal(10, 35), 4, 1, 40, 40, 40, CombatStatMods.None, blocked: false));
    }

    [Fact]
    public void Lethal_still_rolls_after_a_frontal_backstab_is_refused()
    {
        var r = ZoneCombat.RollBlowSkill(new Seq(0), Input(BlowEffect.Backstab, front: true, behind: false));
        Assert.False(r.Landed);
        Assert.Equal(ZoneCombat.LethalOutcome.Full, r.Lethal);
    }

    [Fact]
    public void Lethal_still_rolls_after_a_failed_blow_chance()
    {
        var failed = ZoneCombat.RollBlowSkill(new Seq(99, 10, 35), Input(BlowEffect.FatalBlow, front: true, behind: false));
        Assert.False(failed.Landed);
        Assert.Equal(ZoneCombat.LethalOutcome.Half, failed.Lethal);
    }

    [Fact]
    public void Catalog_carries_acis_lethal_mapping()
    {
        var cat = SkillCombatCatalog.LoadDefault();
        Assert.True(cat.TryGet(30, out var backstab));
        Assert.Equal(BlowEffect.Backstab, backstab.Blow);
        Assert.Equal(30, backstab.BlowChance);
        Assert.Equal((0, 7), (backstab.FullLethal, backstab.HalfLethal));
        Assert.True(cat.TryGet(343, out var lethalShot));
        Assert.Equal((2, 5), (lethalShot.FullLethalAt(1), lethalShot.HalfLethalAt(1)));
        Assert.True(cat.TryGet(321, out var blinding));
        Assert.Equal(1, blinding.FullLethalAt(10));
        Assert.Equal(4, blinding.HalfLethalAt(10));
    }

    sealed class ScriptedLethal(params int[] rolls) : Random
    {
        int _i;
        public override int Next(int maxValue) => rolls[_i++ % rolls.Length] % maxValue;
    }
}