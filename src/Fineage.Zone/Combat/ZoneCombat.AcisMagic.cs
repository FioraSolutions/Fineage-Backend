using Fineage.Game;

namespace Fineage.Zone.Combat;

public static partial class ZoneCombat
{
    /// <summary>
    /// aCis <c>Formulas.calcMagicSuccess</c> fail rate (permille-of-ten-thousand): roll <c>Rnd(10000) &gt; rate</c> succeeds
    /// (<c>ref/acis-382-stable/Formulas.java:1280-1296</c>).
    /// </summary>
    public static int AcisMagicFailRatePermyriad(
        int targetLevel,
        int attackerLevel,
        int skillMagicLevel,
        int levelDepend,
        bool expertiseWeaponPenalty)
    {
        int casterMl = skillMagicLevel > 0 ? skillMagicLevel : attackerLevel;
        int lvlDifference = targetLevel - (casterMl + levelDepend);
        double rate = 100;
        if (lvlDifference > 0)
            rate = Math.Pow(1.166, lvlDifference) * 100;
        if (expertiseWeaponPenalty)
            rate += 6000;
        return (int)Math.Min(rate, 9900);
    }

    /// <summary>aCis <c>calcMagicSuccess</c>: success when <c>Rnd(10000) &gt; rate</c>.</summary>
    public static bool RollAcisMagicSuccess(
        Random rnd,
        int targetLevel,
        int attackerLevel,
        int skillMagicLevel,
        int levelDepend,
        bool expertiseWeaponPenalty) =>
        rnd.Next(10_000) > AcisMagicFailRatePermyriad(
            targetLevel, attackerLevel, skillMagicLevel, levelDepend, expertiseWeaponPenalty);

    /// <summary>
    /// aCis <c>CreatureStat.getMCriticalHit</c> permille without Mobius <c>MaxMCritRate</c> cap
    /// (<c>Formulas.calcMCrit</c>: <c>mRate &gt; Rnd(1000)</c>).
    /// </summary>
    public static int AcisMcritRatePermille(bool armed, double witBonus, CombatStatMods? mods = null)
    {
        double rate = PlayerCombatFormulas.MagicCriticalBase(armed, witBonus);
        if (mods != null && !ReferenceEquals(mods, CombatStatMods.None))
            rate = mods.Apply(CombatStat.MCritRate, rate);
        return Math.Max(0, (int)(rate * 10));
    }

    /// <summary>aCis <c>Formulas.calcMCrit</c>.</summary>
    public static bool RollAcisMCrit(Random rnd, int ratePermille) => ratePermille > rnd.Next(1000);

    /// <summary>
    /// aCis <c>calcMagicDam</c> after base damage: player half-fail / resist, crit <c>×4</c> (no PvP 2.5, no <c>MAGIC_CRIT_DMG</c>).
    /// </summary>
    public static int AcisMagicDamageFor(
        double baseDamage,
        MagicOutcome outcome,
        double randomMultiplier = 1d,
        double pvpAttackerMultiplier = 1d)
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
                damage *= 4;
                break;
        }

        damage *= randomMultiplier;
        damage = ApplyPvpAttackerDamage(damage, pvpAttackerMultiplier);
        return Math.Max(0, (int)damage);
    }

    /// <summary>Inputs for one aCis magic damage roll (failure branch matches pinned <c>calcMagicDam</c>).</summary>
    public readonly record struct AcisMagicRollRequest(
        double MAtk,
        double MDef,
        double Power,
        int AttackerLevel,
        int TargetLevel,
        int SkillMagicLevel,
        int LevelDepend,
        int McritRatePermille,
        bool CasterIsPlayer,
        bool ExpertiseWeaponPenalty,
        int RandomPercent = 0,
        double PvpAttackerMultiplier = 1d);

    /// <summary>
    /// aCis <c>calcMagicDam</c> success / mcrit / failure branch with the same RNG order as the Java handler
    /// (mcrit on permille, then magic success on ten-thousands).
    /// </summary>
    public static (int Damage, MagicOutcome Outcome) RollAcisMagicDamage(Random rnd, in AcisMagicRollRequest req)
    {
        bool mcrit = RollAcisMCrit(rnd, req.McritRatePermille);
        double baseDamage = MagicBaseDamage(req.MAtk, req.MDef, req.Power);
        var outcome = MagicOutcome.Normal;
        if (!RollAcisMagicSuccess(
                rnd,
                req.TargetLevel,
                req.AttackerLevel,
                req.SkillMagicLevel,
                req.LevelDepend,
                req.ExpertiseWeaponPenalty))
        {
            if (req.CasterIsPlayer)
            {
                outcome = RollAcisMagicSuccess(
                        rnd,
                        req.TargetLevel,
                        req.AttackerLevel,
                        req.SkillMagicLevel,
                        req.LevelDepend,
                        req.ExpertiseWeaponPenalty)
                    && req.TargetLevel - req.AttackerLevel <= 9
                    ? MagicOutcome.HalfFail
                    : MagicOutcome.Resisted;
            }
        }
        else if (mcrit)
        {
            outcome = MagicOutcome.Critical;
        }

        double random = req.RandomPercent > 0
            ? 1 + (rnd.Next(2 * req.RandomPercent + 1) - req.RandomPercent) / 100d
            : 1d;
        return (AcisMagicDamageFor(baseDamage, outcome, random, req.PvpAttackerMultiplier), outcome);
    }

}