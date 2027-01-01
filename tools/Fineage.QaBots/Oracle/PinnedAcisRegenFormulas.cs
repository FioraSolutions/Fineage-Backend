namespace Fineage.QaBots.Oracle;

/// <summary>
/// aCis Interlude C6 <c>Formulas.calcHpRegen</c> / <c>calcMpRegen</c> / <c>calcCpRegen</c> and helpers —
/// pinned <c>ref/acis-382-stable/Formulas.java</c> and <c>CreatureTemplate</c> defaults
/// (<c>hpRegen=1.5</c>, <c>mpRegen=0.9</c>).
/// </summary>
public static class PinnedAcisRegenFormulas
{
    public const double DefaultBaseHpReg = 1.5;
    public const double DefaultBaseMpReg = 0.9;

    /// <summary>aCis <c>Creature.getLevelMod()</c>: <c>(100 - 11 + level) / 100</c>.</summary>
    public static double LevelMod(int level) => (100d - 11 + Math.Max(1, level)) / 100d;

    public static double PlayerHpLevelAdd(int level) =>
        level > 10 ? (level - 1) / 10d : 0.5;

    public static double PlayerMpLevelAdd(int level) =>
        0.3 * ((level - 1) / 10d);

    public static double HpInit(int level, double baseHpReg, double conBonus)
    {
        double init = baseHpReg + PlayerHpLevelAdd(level);
        init *= LevelMod(level) * conBonus;
        return Math.Max(1d, init);
    }

    public static double MpInit(int level, double baseMpReg, double menBonus)
    {
        double init = baseMpReg + PlayerMpLevelAdd(level);
        init *= LevelMod(level) * menBonus;
        return Math.Max(1d, init);
    }

    public static double CpInit(int level, double baseHpReg, double conBonus)
    {
        double init = baseHpReg + PlayerHpLevelAdd(level);
        init *= LevelMod(level) * conBonus;
        return Math.Max(1d, init);
    }

    public static double PostureMultiplier(bool sitting, bool moving, bool running) => sitting switch
    {
        true => 1.5,
        false when !moving => 1.1,
        false when running => 0.7,
        _ => 1.0
    };

    /// <summary>aCis <c>calcFestivalRegenModifier</c>: <c>1.0 - distToCenterSq * 0.0005</c>.</summary>
    public static double FestivalRegenMultiplier(int playerX, int playerY, int centerX, int centerY)
    {
        double dx = playerX - centerX;
        double dy = playerY - centerY;
        return 1.0 - (dx * dx + dy * dy) * 0.0005;
    }

    /// <summary>Fold after <c>calcStat</c>: init × posture × hallHp × envHp × rateMult + flat mother tree.</summary>
    public static double FoldHpRate(
        double initAfterCalcStat,
        double postureMult,
        double hallHpMult,
        double envMult,
        double rateMult,
        double motherTreeFlatBonus) =>
        initAfterCalcStat * postureMult * hallHpMult * envMult * rateMult + motherTreeFlatBonus;
}