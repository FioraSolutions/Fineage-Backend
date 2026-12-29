using Fineage.Game;
using Fineage.Game.Skills;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class DebuffLandMetadataTests
{
    [Fact]
    public void Every_debuff_in_skills_json_has_land_rate_metadata_or_guaranteed_activate_rate()
    {
        var catalog = GameData.LoadDefault().Skills;
        var errors = DebuffLandMetadata.CollectValidationErrors(catalog);
        Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors));
    }

    [Fact]
    public void Skill_4038_has_rolling_land_metadata_from_mobius()
    {
        var skill = GameData.LoadDefault().Skills.Require(4038);
        Assert.True(skill.IsDebuff);
        Assert.Equal(80, skill.ActivateRate);
        Assert.Equal("MEN", skill.BasicProperty);
        Assert.Equal(10, skill.LevelData(1).MagicLevel);
        Assert.Equal(80, skill.ActivateRateAt(1));
        Assert.Equal(70, skill.LevelData(5).MagicLevel);
    }

    [Fact]
    public void Skill_4705_and_4706_use_per_level_activate_rate_table()
    {
        foreach (int skillId in new[] { 4705, 4706 })
        {
            var skill = GameData.LoadDefault().Skills.Require(skillId);
            Assert.Equal("MEN", skill.BasicProperty);
            Assert.True(skill.ActivateRateLevels.Length >= 13);
            Assert.Equal(40, skill.ActivateRateAt(1));
            Assert.Equal(43, skill.ActivateRateAt(6));
            Assert.Equal(50, skill.ActivateRateAt(13));
        }
    }

    [Fact]
    public void Skill_1170_land_metadata_matches_mobius_at_first_middle_and_last_rank()
    {
        var skill = GameData.LoadDefault().Skills.Require(1170);
        Assert.Equal("MEN", skill.BasicProperty);
        Assert.Equal(20, skill.ActivateRateAt(1));
        Assert.Equal(25, skill.ActivateRateAt(7));
        Assert.Equal(25, skill.ActivateRateAt(13));
        Assert.Equal(44, skill.LevelData(1).MagicLevel);
        Assert.Equal(62, skill.LevelData(7).MagicLevel);
        Assert.Equal(74, skill.LevelData(13).MagicLevel);
    }

    [Fact]
    public void Sync_debuff_land_meta_self_test_passes()
    {
        string repo = DebuffLandGuaranteedRegistryTests.FindRepoRoot();
        var psi = new System.Diagnostics.ProcessStartInfo
        {
            FileName = "python3",
            Arguments = "scripts/sync_debuff_land_meta_from_mobius.py --self-test",
            WorkingDirectory = repo,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };
        using var proc = System.Diagnostics.Process.Start(psi)!;
        string err = proc.StandardError.ReadToEnd();
        string stdout = proc.StandardOutput.ReadToEnd();
        proc.WaitForExit(30_000);
        Assert.True(proc.ExitCode == 0, stdout + err);
    }

    [Fact]
    public void Mobius_parser_records_unresolved_activate_rate_table_ref()
    {
        string repo = DebuffLandGuaranteedRegistryTests.FindRepoRoot();
        string dir = Path.Combine(repo, "tests", "Fineage.Game.Tests", "Fixtures", "mobius-skills-unresolved");
        var psi = new System.Diagnostics.ProcessStartInfo
        {
            FileName = "python3",
            Arguments =
                "-c \"from pathlib import Path; import sys; sys.path.insert(0, 'scripts'); " +
                "import sync_skill_defs_from_mobius as m; " +
                "mob = m.parse_mobius_skills(Path('" + dir.Replace("\\", "/") + "')); " +
                "assert mob[99001].get('activateRateUnresolved') == '#doesNotExist'\"",
            WorkingDirectory = repo,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };
        using var proc = System.Diagnostics.Process.Start(psi)!;
        string err = proc.StandardError.ReadToEnd();
        proc.WaitForExit(30_000);
        Assert.True(proc.ExitCode == 0, err);
    }
}