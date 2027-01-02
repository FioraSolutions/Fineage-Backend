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
        double magicCritDmg = 1d, double randomMultiplier = 1d, double pvpAttackerMultiplier = 1d)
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
        damage = ApplyPvpAttackerDamage(damage, pvpAttackerMultiplier);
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
        double magicCritDmg = 1d, bool casterIsPlayer = true, int randomPercent = 0,
        double pvpAttackerMultiplier = 1d)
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
        return (MagicDamageFor(baseDamage, outcome, casterIsPlayer && targetIsPlayer, magicCritDmg, random,
            pvpAttackerMultiplier), outcome);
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
    /// Positional (non-PvP) blow roll by loose numbers: <see cref="RollBlowDamage(Random, in BlowDamageInput, int, double)"/>
    /// with a 1× PvP bonus. Kept for the callers that hold raw pAtk/pDef rather than a resolved pair.
    /// </summary>
    public static (int Damage, BlowOutcome Outcome) RollBlowDamage(Random rnd, BlowEffect effect, double pAtk, double pDef,
        double power, bool soulshot, bool front, bool behind, int randomPercent, int baseCritRate, double strBonus,
        double shieldRate = 0, int shieldDef = 0, double critDamageMod = 1d, double weaponTraitBonus = 1d,
        double critDamageAdd = 0)
    {
        _ = effect;
        _ = pAtk;
        _ = front;
        _ = behind;
        _ = weaponTraitBonus;
        var result = RollBlowDamage(rnd, new BlowDamageInput(
            power, SsBoost: 0f, soulshot, critDamageMod, critDamageAdd, CombatStatMods.None, pDef, 1d, randomPercent,
            shieldRate, shieldDef), baseCritRate, strBonus);
        return (result.Damage, result.Critical ? BlowOutcome.Critical : BlowOutcome.Hit);
    }

    /// <summary>
    /// Mobius <c>Lethal</c> effect roll: skipped when skill magicLvl &lt; target level − 6, when the target is not
    /// lethalable (raid / grand boss / NonLethalableNpcs) or when the victim has 1 HP left; both chances scale by
    /// <c>calcAttributeBonus · calcGeneralTraitBonus</c> (<paramref name="chanceMultiplier"/>, 1 for every CT0 target
    /// Fineage models); roll = Rnd(1e6)/1e4; &lt; full → full lethal, &lt; full+half → half lethal.
    /// <para>
    /// The roll returns the <em>outcome only</em>. What the outcome does to the victim depends on the victim kind
    /// (player CP/HP, monster/summon HP) and is decided exactly once, in <c>ZoneWorld.ApplyLethalOutcome</c> — Mobius
    /// <c>Lethal.java:74-106</c>. Nothing here may compute an HP amount: that would be a second copy of the rule.
    /// </para>
    /// </summary>
    public static LethalOutcome RollLethal(Random rnd, int fullLethal, int halfLethal,
        int magicLevel, int targetLevel, int hpAfterDamage, bool lethalable, double chanceMultiplier = 1d)
    {
        if ((fullLethal <= 0 && halfLethal <= 0) || !lethalable || hpAfterDamage <= 1 || magicLevel < targetLevel - 6)
            return LethalOutcome.None;
        double mult = Math.Max(0d, chanceMultiplier);
        double full = Math.Clamp(fullLethal * mult, 0d, 100d);
        double half = Math.Clamp(full + Math.Clamp(halfLethal * mult, 0d, 100d), 0d, 100d);
        double roll = rnd.Next(1000000) / 10000.0;
        if (roll < full)
            return LethalOutcome.Full;
        if (roll < half)
            return LethalOutcome.Half;
        return LethalOutcome.None;
    }

    /// <summary>Mobius calcMagicDam M.Atk multiplier: blessed spiritshot ×4, spiritshot ×2.</summary>
    public static double SpiritshotMAtkMultiplier(int charge) => charge >= 2 ? 4d : charge == 1 ? 2d : 1d;

    /// <summary>
    /// aCis <c>Formulas.calcManaDam</c> (pinned <c>ref/acis-382-stable/Formulas.java:1299-1312</c>).
    /// Spiritshot multipliers apply to <paramref name="mAtk"/> before the formula (BSS ×4, SS ×2).
    /// <paramref name="skillVulnerability"/> is <c>calcSkillVulnerability</c> (MANADAM has no vuln switch case → 1).
    /// </summary>
    public static double CalcAcisManaDam(
        double mAtk,
        double mDef,
        int targetMaxMp,
        double skillPower,
        int spiritshotCharge,
        double skillVulnerability = 1d)
    {
        double atk = mAtk;
        if (spiritshotCharge >= 2)
            atk *= 4d;
        else if (spiritshotCharge == 1)
            atk *= 2d;
        double mp = Math.Max(0, targetMaxMp);
        double damage = Math.Sqrt(Math.Max(0, atk)) * Math.Max(0, skillPower) * (mp / 97d) / Math.Max(1d, mDef);
        return damage * Math.Max(0, skillVulnerability);
    }

    /// <summary>Interlude <c>calcMagicDam</c> core: 91·√mAtk / mDef · power (no fail / crit).</summary>
    public static int MagicDamage(double mAtk, double mDef, double power) =>
        Math.Max(1, (int)MagicBaseDamage(mAtk, mDef, power));

    /// <summary>
    /// Mobius CT0 <c>Formulas.calcPhysDam</c> core (no crit/shots/random/elements):
    /// <c>76 * pAtk * proximity / pDef</c>, min 1. Proximity is 1 front, 1.1 side, 1.2 behind.
    /// </summary>
    public const double PhysDamCoefficient = 76d;

    /// <summary>Mobius proximity factor from the behind/front flags: behind 1.2, front 1, side 1.1.</summary>
    public static double ProximityBonus(bool front, bool behind) => behind ? 1.2 : front ? 1 : 1.1;

    public static double ProximityBonus(SkillPosition position) => position switch
    {
        SkillPosition.Behind => 1.2,
        SkillPosition.Side => 1.1,
        _ => 1d,
    };

    public static int PhysicalDamage(double pAtk, double pDef, double proximity = 1d) =>
        Math.Max(1, (int)(PhysDamCoefficient * Math.Max(0d, pAtk) * Math.Max(0d, proximity) / Math.Max(1d, pDef)));
}
