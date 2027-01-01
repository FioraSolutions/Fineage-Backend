using Fineage.QaBots.Oracle;
using Fineage.QaBots.Scenarios;
using Xunit;

namespace Fineage.QaBots.Tests.Panel;

public sealed class QaPanelScenarioTests
{
    [Fact]
    public void Panel_autonomous_scenario_avoids_loadtest_relocate()
    {
        string path = Path.Combine(
            AcisClassSkillOracle.FindRepoRoot(),
            "tools",
            "Fineage.QaBots",
            "Scenarios",
            "panel-autonomous-24x7.yaml");
        var scenario = QaScenarioLoader.Load(path);
        Assert.False(scenario.RequireLoadtestSpawnRelocate);
        Assert.False(scenario.PlaceBotsAtScenarioSpawn);
        Assert.True(scenario.ForbidLoadtestCombat);
        Assert.Contains(scenario.Steps, s => s.Behavior == "autonomous_progression");
    }
}