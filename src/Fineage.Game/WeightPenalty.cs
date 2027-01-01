namespace Fineage.Game;

/// <summary>
/// Inventory overload (aCis <c>Player.refreshOverloaded</c>,
/// <c>ref/acis-382-stable/java/player/Player-maxLoad-weight-excerpt.java</c>) and the load limit it is measured against
/// (<c>Player.getMaxLoad</c> on the same pin).
/// <para>
/// <c>weightproc = load * 1000 / maxLoad</c> (Java integer division, truncating toward zero),
/// then the level by threshold: <c>&lt; 500 → 0</c>, <c>&lt; 666 → 1</c>, <c>&lt; 800 → 2</c>, <c>&lt; 1000 → 3</c>,
/// else <c>4</c>. Level 0 means no penalty; 1–4 are skill 4270's levels
/// (<c>data/stats/skills/04200-04299.xml:1329-1346</c>: <c>regHp</c>/<c>regMp</c> ×0.5 on every level,
/// <c>runSpd</c> ×1, ×0.5, ×0.5, ×0).
/// </para>
/// <para>
/// Max load is <c>calcStat(Stats.MAX_LOAD, base * AltWeightLimit)</c> where <c>base</c> comes from effective CON
/// (template + henna + gear/passives). Passive <c>maxLoad</c> funcs (Weight Limit 150, armor sets, Quiver of Holding)
/// fold through the same <see cref="CombatStat.WeightLimit"/> pipeline as on aCis.
/// </para>
/// </summary>
public static class WeightPenalty
{
    /// <summary>aCis <c>Player.getMaxLoad</c> power curve constants (382-stable pin).</summary>
    public const double ConPowerBase = 1.029993928;

    public const double ConPowerScale = 30495.627366;

    /// <summary>Skill id aCis adds at levels 1–4 (<c>addSkill(4270, newWeightPenalty)</c> on the pin).</summary>
    public const int SkillId = 4270;

    /// <summary>Highest skill level (the skill XML declares <c>levels="4"</c>).</summary>
    public const int MaxLevel = 4;

    /// <summary>aCis <c>Config.ALT_WEIGHT_LIMIT</c> default.</summary>
    public const double DefaultAltWeightLimit = 1;

    /// <summary>
    /// aCis <c>getMaxLoad</c> base before <c>calcStat(Stats.MAX_LOAD)</c>:
    /// clamps at CON &lt; 1 → 31000, CON &gt; 59 → 176000, else <c>floor(pow(1.029993928, con) * 30495.627366 * alt)</c>.
    /// </summary>
    public static int BaseMaxLoad(int con, double altWeightLimit = DefaultAltWeightLimit)
    {
        if (con < 0)
            throw new ArgumentOutOfRangeException(nameof(con));
        if (altWeightLimit < 0)
            throw new ArgumentOutOfRangeException(nameof(altWeightLimit));
        if (con < 1)
            return 31000;
        if (con > 59)
            return 176000;
        return (int)(Math.Pow(ConPowerBase, con) * ConPowerScale * altWeightLimit);
    }

    /// <summary>
    /// aCis <c>refreshOverloaded</c> level for <paramref name="load"/>.
    /// <paramref name="bonusWeightPenalty"/> is retained for Mobius-era unit tests only; live aCis parity does not subtract it.
    /// </summary>
    public static int Level(long load, int maxLoad, long bonusWeightPenalty = 0)
    {
        if (maxLoad <= 0)
            return 0;

        long weightproc = (load - bonusWeightPenalty) * 1000 / maxLoad;
        if (weightproc < 500)
            return 0;
        if (weightproc < 666)
            return 1;
        if (weightproc < 800)
            return 2;
        if (weightproc < 1000)
            return 3;
        return MaxLevel;
    }

    /// <summary>aCis <c>setIsOverloaded(getCurrentLoad() &gt; maxLoad)</c> on the pin.</summary>
    public static bool IsOverloaded(long load, int maxLoad) => maxLoad > 0 && load > maxLoad;

    /// <summary>
    /// <c>weightproc</c> as used by <see cref="Level"/> (0 when there is no limit). Exposed for diagnostics and tests.
    /// </summary>
    public static long WeightPercent(long load, int maxLoad, long bonusWeightPenalty = 0) =>
        maxLoad <= 0 ? 0 : (load - bonusWeightPenalty) * 1000 / maxLoad;
}