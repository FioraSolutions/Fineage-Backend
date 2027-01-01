using Fineage.Game;

namespace Fineage.Zone.Combat;

public static partial class ZoneCombat
{
    /// <summary>
    /// Mobius <c>Formulas.calcBlowDamage</c> (FatalBlow, <c>Formulas.java:521</c>) and <c>calcBackstabDamage</c>
    /// (<c>Formulas.java:594</c>) as one expression, because the two differ only in where the soulshot boost sits.
    /// Shield handling is Mobius <c>calcShldUse</c>: a perfect block deals 1, a block adds
    /// <c>shldDef</c> to the defence. <c>PVP_PHYS_SKILL_DEF</c> is applied to the defence after that add, exactly as
    /// the Java does inside its <c>isPvP</c> branch.
    /// <code>
    /// base = 77 · (power + pAtk · ss) / (defence · pvpDef)      (FatalBlow)
    /// base = 77 · (power + pAtk) / (defence · pvpDef) · ss      (Backstab)
    /// dmg  = base · critDmg · critDmgPos · defCritDmg · proximity · random · pvpBonus
    ///      + critDmgAdd · 6.1 · 77 / (defence · pvpDef)
    ///      + defCritDmgAdd
    /// dmg *= weaponTrait · generalTrait · random
    /// </code>
    /// The crit terms apply to every blow in Mobius: they sit in the product before <c>calcCrit</c> doubles the
    /// result, and <c>critDmgPos</c> arrives already halved by <see cref="BlowPositionalCritDamage"/>.
    /// </summary>
    public static double BlowDamage(in BlowDamageInput i, ShieldResult shield, double randomMultiplier)
    {
        if (shield == ShieldResult.Perfect)
            return 1d;
        double defence = Math.Max(1d, i.Defence + (shield == ShieldResult.Block ? i.ShieldDef : 0));
        defence *= Math.Max(1e-6, i.DefenceMultiplier);
        double ss = i.Soulshot ? 1.458 : 1;
        double baseMod = i.Effect == BlowEffect.Backstab
            ? 77d * (i.Power + i.PAtk) / defence * ss
            : 77d * (i.Power + i.PAtk * ss) / defence;
        double proximity = i.Behind ? 1.2 : i.Front ? 1 : 1.1;
        double damage = baseMod * i.CritDamageMod * Math.Max(0d, i.DefenceCritDamageMod) * proximity
            + i.CritDamageAdd * 6.1 * 77 / defence
            + i.DefenceCritDamageAdd;
        damage *= Math.Max(0d, i.WeaponTraitBonus);
        damage = ApplyDaggerWeaponVulnerability(damage, i.TargetDefenceMods ?? CombatStatMods.None);
        damage *= Math.Max(0d, randomMultiplier);
        damage = ApplyPvpAttackerDamage(damage, i.PvpBonus);
        return Math.Max(damage, 1d);
    }

    /// <summary>
    /// One blow: Mobius <c>calcShldUse</c> → <see cref="BlowDamage"/> → <c>calcCrit</c>. The single place a blow's
    /// HP is computed, for any attacker/target pair.
    /// </summary>
    /// <param name="critRateMultiplier">Target <c>DEFENCE_CRITICAL_RATE</c> (Light Armor Mastery / Eye of Pa'agrio).</param>
    /// <param name="critRateAdd">Target <c>DEFENCE_CRITICAL_RATE_ADD</c>.</param>
    public static BlowDamageResult RollBlowDamage(Random rnd, in BlowDamageInput i, int baseCritRate, double strBonus,
        double critRateMultiplier = 1d, double critRateAdd = 0d)
    {
        var shield = RollShield(rnd, i.ShieldRate, attackerBow: false);
        double damage = BlowDamage(i, shield, RandomMultiplier(rnd, i.RandomPercent));
        bool crit = RollSkillCrit(rnd, baseCritRate, strBonus, critRateMultiplier, critRateAdd);
        if (crit)
            damage *= 2;
        return new BlowDamageResult(Math.Max(1, (int)damage), crit);
    }

    /// <summary>Mobius <c>getRandomDamageMultiplier</c>: <c>1 + Rnd(−random, random) / 100</c>.</summary>
    static double RandomMultiplier(Random rnd, int randomPercent) =>
        randomPercent > 0 ? 1 + rnd.Next(-randomPercent, randomPercent + 1) / 100d : 1d;
}
