using Fineage.QaBots.Scenarios;
using Fineage.QaBots.Sdk;
using Xunit;

namespace Fineage.QaBots.Tests;

public sealed class QaScenarioTimingTests
{
    [Fact]
    public void Smoke_2c_wall_clock_under_ci_leg_budget()
    {
        var scenario = QaScenarioLoader.Load(
            Path.Combine(RepoRoot(), "tools/Fineage.QaBots/Scenarios/smoke-2c-mini.yaml"));
        int wall = QaScenarioTiming.WallClockSeconds(scenario);
        Assert.Equal(300, wall);
        Assert.Equal(4 * 90 + 45, scenario.Steps.Count * scenario.CommandTimeoutSeconds + 45);
    }

    static string RepoRoot()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir, "Fineage.Backend.slnx")))
                return dir;
            dir = Directory.GetParent(dir)?.FullName;
        }

        throw new InvalidOperationException("repo root not found");
    }
}