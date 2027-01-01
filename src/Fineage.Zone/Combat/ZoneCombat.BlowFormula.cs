using Fineage.Game;

namespace Fineage.Zone.Combat;

public static partial class ZoneCombat
{
    /// <summary>
    /// One blow: shield → aCis <c>calcBlowDamage</c> → optional <c>calcCrit</c> when the skill carries
    /// <c>baseCritRate</c>.
    /// </summary>
    public static BlowDamageResult RollBlowDamage(Random rnd, in BlowDamageInput i, int baseCritRate, double strBonus,
        double critRateMultiplier = 1d, double critRateAdd = 0d)
    {
        var shield = RollShield(rnd, i.ShieldRate, attackerBow: false);
        if (shield == ShieldResult.Perfect)
            return new BlowDamageResult(1, Critical: false);

        double defence = Math.Max(1d, i.Defence + (shield == ShieldResult.Block ? i.ShieldDef : 0));
        double damage = CalcAcisBlowDamage(
            i.Power,
            i.SsBoost,
            i.Soulshot,
            i.CritDamageMod,
            i.CritDamageAdd,
            i.TargetDefenceMods,
            defence,
            i.DefenceMultiplier,
            RandomMultiplier(rnd, i.RandomPercent),
            i.PvpBonus);

        bool crit = RollSkillCrit(rnd, baseCritRate, strBonus, critRateMultiplier, critRateAdd);
        if (crit)
            damage *= 2;
        return new BlowDamageResult(Math.Max(1, (int)damage), crit);
    }

    /// <summary>Mobius <c>getRandomDamageMultiplier</c>: <c>1 + Rnd(−random, random) / 100</c>.</summary>
    static double RandomMultiplier(Random rnd, int randomPercent) =>
        randomPercent > 0 ? 1 + rnd.Next(-randomPercent, randomPercent + 1) / 100d : 1d;
}