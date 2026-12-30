using Fineage.LoadTest.Bot;
using Fineage.LoadTest.Models;
using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Invariants;
using Fineage.QaBots.Scenarios;
using Fineage.QaBots.Sdk;
using Xunit;

namespace Fineage.QaBots.Tests;

public sealed class DisconnectInvariantTests
{
    [Fact]
    public void Disconnected_bot_fails_disconnect_invariant()
    {
        var scenario = new QaScenario
        {
            Name = "dc",
            Password = "test",
            Waypoints = [new QaWaypoint { X = 1, Y = 2, Z = 3 }],
            Steps = [new QaScenarioStep { Id = "r", Behavior = "rest" }]
        };
        var load = new LoadScenario
        {
            Name = "dc",
            BotCount = 1,
            Password = "test",
            ActionWeights = new Dictionary<string, double>()
        };
        var stats = new BotStats { BotId = 0, Disconnected = true };
        var bot = new FineageBotClient(load, 0, stats, new BotPeerDirectory());
        var ctx = new QaBehaviorContext(
            scenario,
            bot,
            new QaActionChannel(bot, new QaTraceRingBuffer()),
            new Random(1),
            new QaInventoryLedger());

        var findings = DisconnectInvariant.CheckFleet([ctx], DateTimeOffset.UtcNow).ToList();
        Assert.Single(findings);
        Assert.Equal("unexpected_disconnect", findings[0].ErrorCode);
    }
}