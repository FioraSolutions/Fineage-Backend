using Fineage.LoadTest.Bot;
using Fineage.LoadTest.Models;
using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Brain;
using Fineage.QaBots.Scenarios;
using Fineage.QaBots.Sdk;
using Xunit;

namespace Fineage.QaBots.Tests.Brain;

public sealed class QaAutonomousReturnPathTests
{
    [Fact]
    public void Panel_scenario_prefers_walk_over_loadtest_teleport()
    {
        var scenario = new QaScenario
        {
            Name = "panel-autonomous",
            RequireLoadtestSpawnRelocate = false,
            SpawnX = 1,
            SpawnY = 2,
            SpawnZ = 3,
        };

        Assert.False(QaAutonomousReturnPath.PreferLoadtestTeleport(scenario));
    }

    [Fact]
    public async Task Loadtest_relocate_behavior_refused_when_scenario_disallows()
    {
        var scenario = new QaScenario
        {
            Name = "panel",
            RequireLoadtestSpawnRelocate = false,
        };
        var load = new LoadScenario { BotCount = 1 };
        var bot = new FineageBotClient(load, 0, new BotStats { BotId = 0 }, new BotPeerDirectory());
        var channel = new QaActionChannel(bot, new QaTraceRingBuffer());
        var ctx = new QaBehaviorContext(scenario, bot, channel, new Random(1), new QaInventoryLedger())
        {
            CurrentStep = new QaScenarioStep
            {
                Waypoints = [new QaWaypoint { X = 10, Y = 20, Z = -3104 }],
            },
        };

        var result = await new QaLoadtestRelocateBehavior().ExecuteAsync(ctx, CancellationToken.None);

        Assert.IsType<QaActionResult.Refused>(result);
    }
}