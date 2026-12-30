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