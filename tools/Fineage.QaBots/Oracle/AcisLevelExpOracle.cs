using Fineage.Game;

namespace Fineage.QaBots.Oracle;

public readonly record struct AcisDeathExpExpectation(
    long ExpBefore,
    long ExpAfter,
    int LevelAfter,
    long LostExp,
    double PercentLost);

/// <summary>
/// aCis level/exp table and <c>L2PcInstance.deathPenalty</c> exp loss on the current level bar.
/// </summary>
public static class AcisLevelExpOracle
{
    public static double DeathPercentLost(int level, bool atWarOrSiege = false, bool festival = false, double karmaRate = 1.0d)
    {
        var ctx = new DeathExpLossContext(
            InsideSiegeZone: atWarOrSiege,
            FestivalParticipant: festival,
            ClanWarEitherSide: atWarOrSiege,
            VictimKarma: karmaRate != 1.0d ? 1 : 0,
            KarmaExpLostRate: karmaRate);
        return ctx.ModifyPercent(AcisDeathExpDefaults.BasePercentForLevel(level));
    }

    public static AcisDeathExpExpectation DeathExpLoss(
        long currentExp,
        int currentLevel,
        bool atWarOrSiege = false,
        bool festival = false,
        double karmaRate = 1.0d)
    {
        if (currentLevel <= 0)
            return new(currentExp, currentExp, currentLevel, 0, 0);

        long barStart = AcisExperienceTable.ExpForLevel(currentLevel);
        long barSize = currentLevel < AcisExperienceTable.MaxLevel
            ? AcisExperienceTable.ExpForLevel(currentLevel + 1) - barStart
            : AcisExperienceTable.ExpForLevel(AcisExperienceTable.MaxLevel) -
              AcisExperienceTable.ExpForLevel(AcisExperienceTable.MaxLevel - 1);
        if (barSize <= 0)
            return new(currentExp, currentExp, currentLevel, 0, 0);

        double percent = DeathPercentLost(currentLevel, atWarOrSiege, festival, karmaRate);
        long lost = (long)Math.Round(barSize * percent / 100d);
        if (lost <= 0)
            return new(currentExp, currentExp, currentLevel, 0, percent);

        long after = Math.Max(0, currentExp - lost);
        long actualLost = currentExp - after;
        int levelAfter = currentLevel;
        if (after < barStart && currentLevel > 1)
            levelAfter = LevelForExp(after);
        return new(currentExp, after, levelAfter, actualLost, percent);
    }

    public static int LevelForExp(long exp)
    {
        int level = 1;
        for (int candidate = 2; candidate <= AcisExperienceTable.MaxLevel; candidate++)
        {
            if (exp < AcisExperienceTable.ExpForLevel(candidate))
                break;
            level = candidate;
        }

        return level;
    }
}