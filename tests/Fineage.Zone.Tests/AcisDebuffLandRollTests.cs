using System.Text.Json;
using Fineage.Zone.Combat;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>aCis <c>Rnd.get(100) &lt; rate</c> debuff land roll ({@link ZoneCombat.RollAcisDebuffLand}).</summary>
public sealed class AcisDebuffLandRollTests
{
    static readonly JsonDocument Goldens = JsonDocument.Parse(
        File.ReadAllText(Path.Combine(RepoRoot(), "data", "acis-debuff-land-goldens.json")));

    /// <summary>Fixed <c>Next(100)</c> sequence for roll tests.</summary>
    sealed class Scripted(int roll) : Random
    {
        public override int Next(int maxValue) => roll;
    }

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(0, 1, false)]
    [InlineData(-3, 0, false)]
    [InlineData(1, 0, true)]
    [InlineData(6.49, 6, true)]
    [InlineData(6.49, 7, false)]
    [InlineData(50, 49, true)]
    [InlineData(50, 50, false)]
    [InlineData(99, 98, true)]
    [InlineData(99, 99, false)]
    public void Roll_matches_acis_threshold(double chancePercent, int roll, bool expected) =>
        Assert.Equal(expected, ZoneCombat.RollAcisDebuffLand(new Scripted(roll), chancePercent));

    [Fact]
    public void Oracle_roll_cases_match_csharp_roll()
    {
        if (!Goldens.RootElement.TryGetProperty("rollCases", out var rollCases))
            return;
        foreach (var c in rollCases.EnumerateArray())
        {
            string name = c.GetProperty("name").GetString()!;
            double rate = c.GetProperty("rate").GetDouble();
            int roll = c.GetProperty("roll").GetInt32();
            bool expected = c.GetProperty("lands").GetBoolean();
            bool actual = ZoneCombat.RollAcisDebuffLand(new Scripted(roll), rate);
            Assert.True(expected == actual, $"{name}: rate={rate} roll={roll} expected {expected} got {actual}");
        }
    }

    static string RepoRoot()
    {
        var dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8 && dir != null; i++)
        {
            if (File.Exists(Path.Combine(dir, "data", "acis-debuff-land-goldens.json")))
                return dir;
            dir = Directory.GetParent(dir)?.FullName;
        }
        throw new FileNotFoundException("repo root");
    }
}