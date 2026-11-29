using Fineage.Game;

namespace Fineage.Zone.Combat;

public static partial class ZoneCombat
{
    /// <summary>Mobius <c>PlayerConfig.MAX_MCRIT_RATE</c> (default 200 ‰), applied by <c>CreatureStat.getMCriticalHit</c>.</summary>
    public const int MaxMCritRate = 200;

    /// <summary>Mobius <c>calcMagicDam</c> core: <c>(91 · √mAtk) / mDef · power</c> (mAtk already ×2 / ×4 for shots).</summary>
    public static double MagicBaseDamage(double mAtk, double mDef, double power) =>
        91d * Math.Sqrt(Math.Max(0, mAtk)) / Math.Max(1d, mDef) * Math.Max(0, power);

    /// <summary>
    /// Mobius <c>calcMagicDam</c> after the base: failure branch (player casters only), crit ×3 (×2.5 player→player)
    /// then <c>MAGIC_CRIT_DMG</c>, then the weapon random multiplier, truncated to int (0 = no hit). A failed magic-success roll never also crits.
    /// </summary>
    public static int MagicDamageFor(double baseDamage, MagicOutcome outcome, bool playerVsPlayer,
        double magicCritDmg = 1d, double randomMultiplier = 1d)
    {
        double damage = baseDamage;
        switch (outcome)
        {
            case MagicOutcome.HalfFail:
                damage /= 2;
                break;
            case MagicOutcome.Resisted:
                damage = 1;
                break;
            case MagicOutcome.Critical:
                damage *= playerVsPlayer ? 2.5 : 3;
                damage *= Math.Max(0, magicCritDmg);
                break;
        }

        damage *= randomMultiplier;
        // Mobius MagicalDamage effect: (int) damage, and nothing happens when it truncates to 0 (a resisted 1.0 × 0.95 deals no damage).
        return Math.Max(0, (int)damage);
    }

    /// <summary>
    /// Mobius <c>Creature.getRandomDamageMultiplier</c> percent: the weapon <c>RANDOM_DAMAGE</c> stat, or
    /// <c>5 + (int)√level</c> with no weapon.
    /// </summary>
    public static int MagicRandomPercent(bool armed, int weaponRandomDamage, int casterLevel) =>
        armed ? weaponRandomDamage : 5 + (int)Math.Sqrt(casterLevel);

    public static (int Damage, MagicOutcome Outcome) RollMagicDamage(Random rnd, double mAtk, double mDef, double power,
        int casterLevel, int magicLevel, int targetLevel, int mCritRate, bool targetIsPlayer = false,
        double magicCritDmg = 1d, bool casterIsPlayer = true, int randomPercent = 0)
    {
        bool mcrit = RollMCrit(rnd, Math.Min(mCritRate, MaxMCritRate));
        double baseDamage = MagicBaseDamage(mAtk, mDef, power);
        var outcome = MagicOutcome.Normal;
        if (!RollMagicSuccess(rnd, targetLevel, magicLevel))
        {
            // Mobius only changes damage on a failed roll for a player caster; an NPC caster keeps full damage and no crit.
            if (casterIsPlayer)
            {
                outcome = RollMagicSuccess(rnd, targetLevel, magicLevel) && targetLevel - casterLevel <= 9
                    ? MagicOutcome.HalfFail
                    : MagicOutcome.Resisted;
            }
        }
        else if (mcrit)
        {
            outcome = MagicOutcome.Critical;
        }

        double random = randomPercent > 0 ? 1 + (rnd.Next(2 * randomPercent + 1) - randomPercent) / 100d : 1d;
        return (MagicDamageFor(baseDamage, outcome, casterIsPlayer && targetIsPlayer, magicCritDmg, random), outcome);
    }

    public enum BlowOutcome { Failed, Hit, Critical }
    public enum LethalOutcome { None, Full, Half }

    /// <summary>Mobius blow position factor: front 1, side 1.5, behind 2 (calcBlowSuccess sideMod).</summary>
    public static double BlowSideMod(bool front, bool behind) => front ? 1 : behind ? 2 : 1.5;

    /// <summary>
    /// Mobius calcBlowSuccess threshold: <c>calcStat(BLOW_RATE, blowChance · DEX bonus · sideMod)</c> (may exceed 100;
    /// the roll is <c>Rnd(100) &lt; rate</c>). <paramref name="blowRateMod"/> is the folded BLOW_RATE multiplier.
    /// </summary>
    public static double BlowSuccessRate(int blowChance, double dexBonus, bool front, bool behind, double blowRateMod = 1d) =>
        blowChance * dexBonus * BlowSideMod(front, behind) * Math.Max(0, blowRateMod);

    /// <summary>Mobius calcBlowSuccess: Rnd(100) &lt; <see cref="BlowSuccessRate"/>.</summary>
    public static bool RollBlowSuccess(Random rnd, int blowChance, double dexBonus, bool front, bool behind,
        double blowRateMod = 1d) =>
        rnd.Next(100) < BlowSuccessRate(blowChance, dexBonus, front, behind, blowRateMod);

    /// <summary>
    /// Mobius <c>calcBlowDamage</c> (FatalBlow) / <c>calcBackstabDamage</c> plus the effect's <c>calcCrit</c>:
    /// <c>base = 77·(power + pAtk·ss1.458)/pDef</c> (Backstab: <c>77·(power + pAtk)/pDef·ss1.458</c>);
    /// <c>damage = base · CRITICAL_DAMAGE · criticalModPos · proximity + critDmgAdd·6.1·77/pDef</c>, then
    /// <c>· weaponTrait · randomWeaponMod</c>, <c>max(damage, 1)</c>, and finally <c>×2</c> when the skill crit
    /// (<c>baseCritRate·10·STR</c> ‰) lands. The crit-damage multiplier and the flat add are applied to every
    /// blow, crit or not (Mobius folds them before the crit roll). A perfect shield block returns 1 and can still
    /// be doubled by the crit roll. <paramref name="critDamageMod"/> already carries the halved positional bonus.
    /// </summary>
    public static (int Damage, BlowOutcome Outcome) RollBlowDamage(Random rnd, BlowEffect effect, double pAtk, double pDef,
        double power, bool soulshot, bool front, bool behind, int randomPercent, int baseCritRate, double strBonus,
        double shieldRate = 0, int shieldDef = 0, double critDamageMod = 1d, double weaponTraitBonus = 1d,
        double critDamageAdd = 0)
    {
        var shield = RollShield(rnd, shieldRate, false);
        double damage;
        if (shield == ShieldResult.Perfect)
        {
            damage = 1;
        }
        else
        {
            double def = Math.Max(1d, pDef + (shield == ShieldResult.Block ? shieldDef : 0));
            double proximity = behind ? 1.2 : front ? 1 : 1.1;
            double ss = soulshot ? 1.458 : 1;
            double baseMod = effect == BlowEffect.Backstab
                ? 77d * (power + pAtk) / def * ss
                : 77d * (power + pAtk * ss) / def;
            damage = baseMod * critDamageMod * proximity + critDamageAdd * 6.1 * 77 / def;
            damage *= weaponTraitBonus;
            if (randomPercent > 0)
                damage *= 1 + rnd.Next(-randomPercent, randomPercent + 1) / 100d;
            damage = Math.Max(damage, 1d);
        }
        bool crit = RollSkillCrit(rnd, baseCritRate, strBonus);
        if (crit)
            damage *= 2;
        return (Math.Max(1, (int)damage), crit ? BlowOutcome.Critical : BlowOutcome.Hit);
    }

    /// <summary>
    /// Mobius <c>Lethal</c> effect vs a monster: skipped when skill magicLvl &lt; target level − 6 or the target is not
    /// lethalable (raid / grand boss); both chances scale by <c>calcAttributeBonus · calcGeneralTraitBonus</c>
    /// (<paramref name="chanceMultiplier"/>, 1 for every CT0 target Fineage models); roll = Rnd(1e6)/1e4;
    /// &lt; full → HP 1, &lt; full+half → HP ×0.5. Returns the extra HP to remove after <paramref name="hpAfterDamage"/>.
    /// </summary>
    public static (int ExtraDamage, LethalOutcome Outcome) RollLethal(Random rnd, int fullLethal, int halfLethal,
        int magicLevel, int targetLevel, int hpAfterDamage, bool lethalable = true, double chanceMultiplier = 1d)
    {
        if ((fullLethal <= 0 && halfLethal <= 0) || !lethalable || hpAfterDamage <= 1 || magicLevel < targetLevel - 6)
            return (0, LethalOutcome.None);
        double mult = Math.Max(0d, chanceMultiplier);
        double full = Math.Clamp(fullLethal * mult, 0d, 100d);
        double half = Math.Clamp(full + Math.Clamp(halfLethal * mult, 0d, 100d), 0d, 100d);
        double roll = rnd.Next(1000000) / 10000.0;
        if (roll < full)
            return (hpAfterDamage - 1, LethalOutcome.Full);
        if (roll < half)
            return (hpAfterDamage - (int)(hpAfterDamage * 0.5), LethalOutcome.Half);
        return (0, LethalOutcome.None);
    }

    /// <summary>Mobius calcMagicDam M.Atk multiplier: blessed spiritshot ×4, spiritshot ×2.</summary>
    public static double SpiritshotMAtkMultiplier(int charge) => charge >= 2 ? 4d : charge == 1 ? 2d : 1d;

    /// <summary>Interlude <c>calcMagicDam</c> core: 91·√mAtk / mDef · power (no fail / crit).</summary>
    public static int MagicDamage(double mAtk, double mDef, double power) =>
        Math.Max(1, (int)MagicBaseDamage(mAtk, mDef, power));

    /// <summary>
    /// Mobius CT0 <c>Formulas.calcPhysDam</c> core (no crit/shots/random/elements):
    /// <c>76 * pAtk * proximity / pDef</c>, min 1. Proximity is 1 front, 1.1 side, 1.2 behind.
    /// </summary>
    public const double PhysDamCoefficient = 76d;

    public static double ProximityBonus(SkillPosition position) => position switch
    {
        SkillPosition.Behind => 1.2,
        SkillPosition.Side => 1.1,
        _ => 1d,
    };

    public static int PhysicalDamage(double pAtk, double pDef, double proximity = 1d) =>
        Math.Max(1, (int)(PhysDamCoefficient * Math.Max(0d, pAtk) * Math.Max(0d, proximity) / Math.Max(1d, pDef)));
}
