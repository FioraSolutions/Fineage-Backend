using Fineage.Game.Skills;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class AcisSkillMdotTests
{
    [Theory]
    [InlineData(1338, false, 10, 3, 72, 1)]
    [InlineData(1339, false, 5, 2, 40, 1)]
    [InlineData(1343, false, 5, 2, 40, 1)]
    [InlineData(1001, true, 0, 3, 3, 1)]
    [InlineData(1283, true, 0, 3, 15, 1)]
    [InlineData(4140, false, 20, 3, 3.0, 1)]
    [InlineData(4140, false, 20, 3, 3.3, 2)]
    [InlineData(1102, false, 10, 3, 12, 1)]
    [InlineData(1210, false, 10, 3, 21, 1)]
    public void Mdot_rows_match_acis_xml(
        int skillId,
        bool infinite,
        int ticks,
        int periodSeconds,
        double mpPerTick,
        int level)
    {
        var mdots = SkillMdotCatalog.LoadDefault();
        Assert.True(mdots.TryGet(skillId, out var row));
        Assert.Equal(periodSeconds, row.PeriodSeconds);
        Assert.Equal(infinite, row.Infinite);
        if (infinite)
            Assert.Equal(0, row.TickCountAt(level));
        else
            Assert.Equal(ticks, row.TickCountAt(level));
        Assert.Equal(mpPerTick, row.MpAt(level));
    }

    [Fact]
    public void Registered_mdot_rows_validate_against_skills_json()
    {
        var catalog = SkillCatalog.Load(Path.Combine(AppContext.BaseDirectory, "data", SkillCatalog.FileName));
        var mdots = SkillMdotCatalog.LoadDefault();
        var errors = AcisSkillMdotMetadata.CollectValidationErrors(catalog.Skills, mdots);
        Assert.Empty(errors);
    }

    [Fact]
    public void Sync_acis_skill_mdot_check_passes()
    {
        string repo = DebuffLandGuaranteedRegistryTests.FindRepoRoot();
        var psi = new System.Diagnostics.ProcessStartInfo
        {
            FileName = "python3",
            Arguments = "scripts/sync_acis_skill_mdot.py --check",
            WorkingDirectory = repo,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };
        using var proc = System.Diagnostics.Process.Start(psi)!;
        string err = proc.StandardError.ReadToEnd();
        string stdout = proc.StandardOutput.ReadToEnd();
        proc.WaitForExit(60_000);
        Assert.True(proc.ExitCode == 0, stdout + err);
    }
}