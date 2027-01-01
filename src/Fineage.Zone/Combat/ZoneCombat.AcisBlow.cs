using Fineage.Game;

namespace Fineage.Zone.Combat;

public static partial class ZoneCombat
{
    /// <summary>aCis <c>Formulas.calcBlow</c> DEX factor: <c>1.0 + (dex − 20) / 100</c>.</summary>
    public static double AcisBlowDexFactor(int dex) => 1.0 + (dex - 20) / 100.0;

    /// <summary>Folds <see cref="CombatStat.BlowRate"/> on the base blow chance in aCis XML <c>order</c>.</summary>
    public static double FoldBlowRate(in CombatStatMods attackerMods, double baseChance) =>
        attackerMods.Apply(CombatStat.BlowRate, baseChance);

    /// <summary>aCis <c>Formulas.calcBlow</c>: <c>calcStat(BLOW_RATE, chance × dexFactor) &gt; Rnd(100)</c>.</summary>
    public static bool RollAcisBlow(Random rnd, int blowChance, int attackerDex, in CombatStatMods attackerMods)
    {
        double rate = FoldBlowRate(attackerMods, blowChance * AcisBlowDexFactor(attackerDex));
        return rate > rnd.Next(100);
    }

    /// <summary>NPC ids hard-blocked in aCis <c>Formulas.calcLethalHit</c> before any roll.</summary>
    public static readonly int[] AcisLethalImmuneNpcIds = [22215, 22216, 22217, 35062];

    /// <summary>aCis <c>calcLethalHit</c> early return: raid-related targets, doors, and the Tyrannosaurus / HQ blocklist.</summary>
    public static bool AcisLethalBlocked(bool raidRelated, bool isDoor, int npcId)
    {
        if (raidRelated || isDoor)
            return true;
        foreach (var id in AcisLethalImmuneNpcIds)
        {
            if (id == npcId)
                return true;
        }
        return false;
    }

    /// <summary>aCis <c>Formulas.calcLethal</c> before the ×10 <c>LETHAL_RATE</c> fold (per-mille scale after ×10).</summary>
    public static double CalcAcisLethalChance(
        int baseLethal,
        int magicLevel,
        int attackerLevel,
        int targetLevel,
        in CombatStatMods attackerMods)
    {
        double chance;
        if (magicLevel > 0)
        {
            int delta = ((magicLevel + attackerLevel) / 2) - 1 - targetLevel;
            if (delta >= -3)
                chance = baseLethal * ((double)attackerLevel / targetLevel);
            else if (delta is >= -9 and < -3)
                chance = -3.0 * (baseLethal / (double)delta);
            else
                chance = baseLethal / 15.0;
        }
        else
            chance = baseLethal * ((double)attackerLevel / targetLevel);

        return 10 * attackerMods.Apply(CombatStat.LethalRate, chance);
    }

    /// <summary>
    /// aCis <c>calcLethalHit</c> outcome only: <c>lethal2</c> (full) before <c>lethal1</c> (half);
    /// each band uses its own <c>Rnd(1000) &lt; calcLethal</c>.
    /// </summary>
    public static LethalOutcome RollAcisLethalHit(
        Random rnd,
        int lethal1,
        int lethal2,
        int magicLevel,
        int attackerLevel,
        int targetLevel,
        in CombatStatMods attackerMods,
        bool blocked)
    {
        if (blocked || (lethal1 <= 0 && lethal2 <= 0))
            return LethalOutcome.None;
        if (lethal2 > 0)
        {
            double full = CalcAcisLethalChance(lethal2, magicLevel, attackerLevel, targetLevel, attackerMods);
            if (rnd.Next(1000) < full)
                return LethalOutcome.Full;
        }
        if (lethal1 > 0)
        {
            double half = CalcAcisLethalChance(lethal1, magicLevel, attackerLevel, targetLevel, attackerMods);
            if (rnd.Next(1000) < half)
                return LethalOutcome.Half;
        }
        return LethalOutcome.None;
    }

    /// <summary>aCis <c>Formulas.calcBlowDamage</c> coefficient (<c>70. / defence</c>).</summary>
    public const double AcisBlowDamageCoefficient = 70d;

    /// <summary>
    /// Pinned aCis <c>calcBlowDamage</c> before shield and random: power + soulshot/ssBoost, crit stat product,
    /// <c>CRIT_VULN</c>, <c>DAGGER_WPN_VULN</c>, and <c>70 / defence</c>.
    /// </summary>
    public static double CalcAcisBlowDamage(
        double power,
        float ssBoost,
        bool soulshot,
        double critDamageMod,
        double critDamageAdd,
        in CombatStatMods targetDefenceMods,
        double defence,
        double defenceMultiplier,
        double randomMultiplier,
        double pvpBonus)
    {
        defence = Math.Max(1d, defence) * Math.Max(1e-6, defenceMultiplier);
        double skillPower = power;
        double damage = 0d;
        if (soulshot && ssBoost > 0)
            skillPower *= ssBoost;
        damage += skillPower;
        damage *= Math.Max(0d, critDamageMod);
        damage += Math.Max(0d, critDamageAdd) * 6.5;
        damage *= Math.Max(0d, targetDefenceMods.Apply(CombatStat.CritVuln, 1d));
        damage = ApplyDaggerWeaponVulnerability(damage, targetDefenceMods);
        damage *= AcisBlowDamageCoefficient / defence;
        damage *= Math.Max(0d, randomMultiplier);
        damage = ApplyPvpAttackerDamage(damage, pvpBonus);
        return Math.Max(damage, 1d);
    }
}