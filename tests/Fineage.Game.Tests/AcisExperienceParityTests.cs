using Fineage.Game;
using Fineage.QaBots.Oracle;
using Fineage.Zone.Combat;
using Xunit;

namespace Fineage.Game.Tests;

/// <summary>
/// Experience table in data/experience.json matches pinned aCis <c>Experience.LEVEL</c>
/// (tools/Fineage.QaBots/Oracle/AcisExperienceTable.cs).
/// </summary>
public sealed class AcisExperienceParityTests
{
    [Theory]
    [InlineData(2, 68L)]
    [InlineData(80, 4_200_000_000L)]
    [InlineData(81, 6_299_994_999L)]
    public void Cumulative_exp_matches_acis_pin(int level, long expected)
    {
        Assert.Equal(expected, AcisExperienceTable.ExpForLevel(level));
        var table = GameData.LoadDefault().Classes.Experience;
        Assert.Equal(expected, table.ExpToBeLevel(level));
    }

    [Fact]
    public void Max_player_level_is_81_per_acis_cap()
    {
        var table = GameData.LoadDefault().Classes.Experience;
        Assert.Equal(81, table.MaxLevel);
        Assert.Equal(81, table.HighestRow);
    }

    [Fact]
    public void L80_L81_boundary_does_not_delevel_when_threshold_is_corrected()
    {
        long l80 = AcisExperienceTable.ExpForLevel(80);
        long l81 = AcisExperienceTable.ExpForLevel(81);
        long wrongL81 = 6_300_000_000L;

        var wrongTable = BuildTable(wrongL81);
        var rightTable = GameData.LoadDefault().Classes.Experience;

        for (long exp = l80; exp <= wrongL81; exp += Math.Max(1, (wrongL81 - l80) / 40))
        {
            int oldLevel = PlayerDeathConsequenceRules.LevelForExp(wrongTable, exp);
            int newLevel = PlayerDeathConsequenceRules.LevelForExp(rightTable, exp);
            Assert.True(
                newLevel >= oldLevel,
                $"exp={exp}: corrected table level {newLevel} < old threshold table level {oldLevel}");
        }

        Assert.Equal(80, PlayerDeathConsequenceRules.LevelForExp(rightTable, l81 - 1));
        Assert.Equal(81, PlayerDeathConsequenceRules.LevelForExp(rightTable, l81));
    }

    static ExperienceTable BuildTable(long level81Threshold)
    {
        var rows = new long[82];
        for (int level = 1; level <= 81; level++)
            rows[level] = AcisExperienceTable.ExpForLevel(level);
        rows[81] = level81Threshold;
        return new ExperienceTable(81, maxPetLevel: 80, rows);
    }
}