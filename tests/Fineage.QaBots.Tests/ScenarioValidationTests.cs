using Fineage.QaBots.Scenarios;
using Xunit;

namespace Fineage.QaBots.Tests;

public sealed class ScenarioValidationTests
{
    [Fact]
    public void Empty_steps_is_rejected()
    {
        var scenario = new QaScenario
        {
            Name = "bad",
            LoginHost = "127.0.0.1",
            Waypoints = [new QaWaypoint { X = 1, Y = 2, Z = 3 }]
        };
        var ex = Assert.Throws<InvalidOperationException>(() => QaScenarioLoader.Validate(scenario));
        Assert.Contains("steps", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Smoke_1a_yaml_loads_with_steps()
    {
        string path = RepoScenario("smoke-1a.yaml");
        var scenario = QaScenarioLoader.Load(path);
        Assert.Equal("smoke-1a", scenario.Name);
        Assert.True(scenario.Steps.Count >= 6);
        Assert.True(scenario.Waypoints.Count >= 2);
    }

    [Fact]
    public void Smoke_1b_yaml_loads_quest_start()
    {
        string path = RepoScenario("smoke-1b.yaml");
        var scenario = QaScenarioLoader.Load(path);
        Assert.Equal("smoke-1b", scenario.Name);
        Assert.Equal(10, scenario.ExpectedStartingLevel);
        Assert.Contains(scenario.Steps, s => s.Behavior == "quest_dialog" && s.QuestId == 101);
    }

    [Fact]
    public void Smoke_2b_party_mini_loads()
    {
        var scenario = QaScenarioLoader.Load(RepoScenario("smoke-2b-party-mini.yaml"));
        Assert.Equal(2, scenario.BotCount);
        Assert.True(scenario.RequireLoadtestSpawnRelocate);
        Assert.Contains(scenario.Steps, s => s.Behavior == "party_shared_kill");
    }

    [Fact]
    public void Smoke_2b_clan_mini_loads()
    {
        var scenario = QaScenarioLoader.Load(RepoScenario("smoke-2b-clan-mini.yaml"));
        Assert.True(scenario.RequireLoadtestSpawnRelocate);
        Assert.Contains(scenario.Steps, s => s.Behavior == "clan_invite_expect_join_penalty");
    }

    [Fact]
    public void Soak_50_2c_yaml_loads_soak_profile()
    {
        string? prev = Environment.GetEnvironmentVariable("FINEAGE_QA_SOAK_SECONDS");
        Environment.SetEnvironmentVariable("FINEAGE_QA_SOAK_SECONDS", "120");
        try
        {
            string path = RepoScenario("soak-50-2c.yaml");
            var scenario = QaScenarioLoader.Load(path);
            Assert.True(scenario.Soak);
            Assert.Equal(50, scenario.BotCount);
            Assert.Equal("bots-50-town", scenario.PerfGateScenarioName);
        }
        finally
        {
            Environment.SetEnvironmentVariable("FINEAGE_QA_SOAK_SECONDS", prev);
        }
    }

    [Fact]
    public void Smoke_2a_mini_yaml_loads_skill_steps()
    {
        string path = RepoScenario("smoke-2a-mini.yaml");
        var scenario = QaScenarioLoader.Load(path);
        Assert.Equal(3, scenario.BotCount);
        Assert.Contains(scenario.Steps, s => s.Behavior == "skill_rotation");
        Assert.Contains(scenario.Steps, s => s.Behavior == "skill_weapon_refusal");
        Assert.DoesNotContain(scenario.Steps, s => s.Behavior == "assert_acis_skills");
    }

    internal static string RepoScenario(string file)
    {
        string? dir = AppContext.BaseDirectory;
        for (int i = 0; i < 10 && dir != null; i++)
        {
            string candidate = Path.Combine(dir, "tools", "Fineage.QaBots", "Scenarios", file);
            if (File.Exists(candidate))
                return candidate;
            dir = Directory.GetParent(dir)?.FullName;
        }

        throw new FileNotFoundException(file);
    }
}