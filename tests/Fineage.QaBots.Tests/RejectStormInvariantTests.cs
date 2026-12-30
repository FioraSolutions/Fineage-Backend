using Fineage.QaBots.Scenarios;
using Xunit;

namespace Fineage.QaBots.Tests;

public sealed class RejectStormInvariantTests
{
    [Fact]
    public void Mixed_expected_starting_levels_fail_fast()
    {
        var scenario = new QaScenario
        {
            Name = "uniform-level",
            BotCount = 2,
            ExpectedStartingLevel = 10,
            Waypoints = [new QaWaypoint { X = 1, Y = 2, Z = 3 }],
            Steps = [new QaScenarioStep { Id = "x", Behavior = "rest" }],
            Bots =
            [
                new QaBotProfile { BotId = 0, ClassId = 0, ExpectedStartingLevel = 10 },
                new QaBotProfile { BotId = 1, ClassId = 18, ExpectedStartingLevel = 1 }
            ]
        };
        var ex = Assert.Throws<InvalidOperationException>(() => QaScenarioFleet.ValidateUniformStartingLevel(scenario));
        Assert.Contains("uniform", ex.Message, StringComparison.OrdinalIgnoreCase);
    }
}