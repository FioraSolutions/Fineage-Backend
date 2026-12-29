using Fineage.Game;
using Fineage.Game.Skills;
using Xunit;

namespace Fineage.Game.Tests;

/// <summary>PR B1: aCis debuff land metadata loaded from skills.json; not used at runtime until PR B2.</summary>
public sealed class AcisDebuffLandMetaCatalogTests
{
    [Fact]
    public void LevelDepend_zero_survives_catalog_load()
    {
        const string json = """
            {
              "skills": [{
                "skillId": 990010,
                "name": "AcisMetaProbe",
                "passive": false,
                "operateType": "A2",
                "targetType": "ONE",
                "castRange": 0,
                "reuseDelayMs": 0,
                "abnormalTimeSeconds": 0,
                "isDebuff": true,
                "levelDepend": 0,
                "effectType": "DEBUFF",
                "effectPower": 80,
                "acisSkillType": "DEBUFF",
                "canBeReflected": true,
                "acisCastRange": -1,
                "levelData": [{
                  "level": 1,
                  "mpConsume": 0,
                  "power": 0,
                  "hitTimeMs": 1,
                  "coolTimeMs": 0,
                  "magicLevel": 10
                }]
              }]
            }
            """;
        var skill = SkillCatalog.Parse(json, "test").Require(990010);
        Assert.True(skill.LevelDependImported);
        Assert.Equal(0, skill.LevelDepend);
    }

    [Fact]
    public void Skill_4038_acis_land_metadata_matches_pinned_datapack()
    {
        var skill = GameData.LoadDefault().Skills.Require(4038);
        Assert.Equal(1, skill.LevelDepend);
        Assert.Equal("DEBUFF", skill.EffectType);
        Assert.Equal(80, skill.EffectPower);
        Assert.False(skill.IgnoreResists);
        Assert.NotEmpty(skill.LandEffectTemplates);
        Assert.Equal("Debuff", skill.LandEffectTemplates[0].Name);
    }

    [Fact]
    public void Skill_1206_wind_shackle_acis_levelDepend_is_two()
    {
        var skill = GameData.LoadDefault().Skills.Require(1206);
        Assert.Equal(2, skill.LevelDepend);
        Assert.Equal("DEBUFF", skill.EffectType);
        Assert.Equal(80, skill.EffectPower);
    }

    [Fact]
    public void Sync_acis_debuff_meta_check_passes()
    {
        string repo = DebuffLandGuaranteedRegistryTests.FindRepoRoot();
        var psi = new System.Diagnostics.ProcessStartInfo
        {
            FileName = "python3",
            Arguments = "scripts/sync_acis_debuff_land_meta.py --check",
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