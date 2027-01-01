namespace Fineage.QaBots.Oracle;

/// <summary>
/// aCis <c>Player.getMaxLoad</c> / <c>refreshOverloaded</c> weightproc — pinned
/// <c>ref/acis-382-stable/java/player/Player-maxLoad-weight-excerpt.java</c> (382-stable @452cd109).
/// </summary>
public static class PinnedAcisMaxLoadFormulas
{
    public const double ConPowerBase = 1.029993928;
    public const double ConPowerScale = 30495.627366;

    /// <summary>Base passed to <c>calcStat(Stats.MAX_LOAD, …)</c> before skill folds.</summary>
    public static int BaseBeforeSkills(int con, double altWeightLimit = 1)
    {
        if (altWeightLimit < 0)
            throw new ArgumentOutOfRangeException(nameof(altWeightLimit));
        if (con < 1)
            return 31000;
        if (con > 59)
            return 176000;
        double baseLoad = Math.Pow(ConPowerBase, con) * ConPowerScale * altWeightLimit;
        return (int)baseLoad;
    }

    /// <summary><c>refreshOverloaded</c> level from raw load and max (no weight-penalty subtraction).</summary>
    public static int WeightPenaltyLevel(long currentLoad, int maxLoad)
    {
        if (maxLoad <= 0)
            return 0;
        int weightproc = (int)(currentLoad * 1000 / maxLoad);
        if (weightproc < 500)
            return 0;
        if (weightproc < 666)
            return 1;
        if (weightproc < 800)
            return 2;
        if (weightproc < 1000)
            return 3;
        return 4;
    }

    public static bool IsOverloaded(long currentLoad, int maxLoad) => maxLoad > 0 && currentLoad > maxLoad;
}