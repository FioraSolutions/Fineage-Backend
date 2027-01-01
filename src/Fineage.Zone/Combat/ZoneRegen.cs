namespace Fineage.Zone.Combat;

/// <summary>
/// aCis Interlude C6 <c>Formulas.calcHpRegen</c> / <c>calcMpRegen</c> / <c>calcCpRegen</c>
/// (<c>ref/acis-382-stable/Formulas.java</c>).
/// </summary>
/// <remarks>
/// Player <c>init</c> uses per-class template <c>baseHpReg</c> / <c>baseMpReg</c> (aCis
/// <c>CreatureTemplate</c> defaults 1.5 / 0.9 when class XML omits them), a level add-on, then
/// <c>levelMod × CON/MEN</c> and <c>max(1, …)</c>. Posture, clan hall, festival, siege, and rate
/// multipliers apply <b>after</b> <c>calcStat(REGENERATE_*_RATE, init)</c> in <see cref="World.ZoneWorld"/>.
/// Combat does not pause regeneration; aCis only stops regen on death or when a bar is full.
/// </remarks>
public static class ZoneRegen
{
    /// <summary>aCis <c>Formulas.getRegeneratePeriod</c>.</summary>
    public const int DefaultTickMs = 3000;

    /// <summary>aCis <c>CreatureTemplate</c> default when class XML has no <c>hpRegen</c>.</summary>
    public const double DefaultBaseHpReg = 1.5;

    /// <summary>aCis <c>CreatureTemplate</c> default when class XML has no <c>mpRegen</c>.</summary>
    public const double DefaultBaseMpReg = 0.9;

    /// <summary>How the creature is postured this tick (aCis <c>isSitting</c> / <c>isMoving</c> / <c>isRunning</c> order).</summary>
    public enum Posture
    {
        Walking,
        Standing,
        Running,
        Sitting
    }

    /// <summary>aCis <c>Creature.getLevelMod()</c>: <c>(100 - 11 + level) / 100</c>.</summary>
    public static double LevelMod(int level) => (100d - 11 + Math.Max(1, level)) / 100d;

    public static double PostureMultiplier(Posture posture) => posture switch
    {
        Posture.Sitting => 1.5,
        Posture.Standing => 1.1,
        Posture.Running => 0.7,
        _ => 1.0
    };

    public static double PlayerHpLevelAdd(int level) =>
        level > 10 ? (level - 1) / 10d : 0.5;

    public static double PlayerMpLevelAdd(int level) =>
        0.3 * ((level - 1) / 10d);

    /// <summary>HP <c>init</c> before <c>REGENERATE_HP_RATE</c> and posture / zone multipliers.</summary>
    public static double HpInit(int level, double baseHpReg, double conBonus)
    {
        double init = baseHpReg + PlayerHpLevelAdd(level);
        init *= LevelMod(level) * conBonus;
        return Math.Max(1d, init);
    }

    /// <summary>MP <c>init</c> before <c>REGENERATE_MP_RATE</c> and posture / zone multipliers.</summary>
    public static double MpInit(int level, double baseMpReg, double menBonus)
    {
        double init = baseMpReg + PlayerMpLevelAdd(level);
        init *= LevelMod(level) * menBonus;
        return Math.Max(1d, init);
    }

    /// <summary>CP <c>init</c> before <c>REGENERATE_CP_RATE</c> (uses template <c>baseHpReg</c> per aCis).</summary>
    public static double CpInit(int level, double baseHpReg, double conBonus)
    {
        double init = baseHpReg + PlayerHpLevelAdd(level);
        init *= LevelMod(level) * conBonus;
        return Math.Max(1d, init);
    }

    /// <summary>aCis <c>calcFestivalRegenModifier</c> plan distance squared in XY.</summary>
    public static double FestivalRegenMultiplier(int playerX, int playerY, int centerX, int centerY)
    {
        double dx = playerX - centerX;
        double dy = playerY - centerY;
        return 1.0 - (dx * dx + dy * dy) * 0.0005;
    }
}