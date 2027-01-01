using Fineage.LoadTest.Bot;
using Fineage.LoadTest.Models;
using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Brain;
using Fineage.QaBots.Director;
using Fineage.QaBots.Perception;
using Fineage.QaBots.Scenarios;
using Fineage.QaBots.Sdk;
using Xunit;

namespace Fineage.QaBots.Tests.Director;

public sealed class QaDirectorOfflineTests
{
    [Fact]
    public async Task Offline_director_returns_null_goal()
    {
        var offline = new OfflineQaLlmDirector();
        string? raw = await offline.RequestGoalJsonAsync("{}", CancellationToken.None);
        Assert.Null(raw);

        var budget = new TestDirectorBudget();
        var settings = () => new QaDirectorRuntimeSettings(
            Enabled: true,
            MaxCallsPerHour: 10,
            MaxTokensPerHour: 0,
            MaxCallsPerDay: 10,
            MaxTokensPerDay: 0);
        var service = new QaDirectorService(offline, budget, settings);
        var scenario = new QaScenario { Name = "dir-offline", Seed = 1 };
        var load = new LoadScenario { Name = "dir-offline", BotCount = 1 };
        var bot = new FineageBotClient(load, 0, new BotStats { BotId = 0 }, new BotPeerDirectory());
        var ctx = new QaBehaviorContext(scenario, bot, new QaActionChannel(bot, new QaTraceRingBuffer()), new Random(1), new QaInventoryLedger());
        var snap = new QaWorldSnapshot(
            1,
            -71338,
            258271,
            -3104,
            80,
            100,
            40,
            50,
            1,
            0,
            0,
            0,
            false,
            null,
            new QaEquippedSnapshot([], [], 0, 1),
            [],
            DateTimeOffset.UtcNow);
        var perception = new BotPerceptionSnapshot
        {
            Id = "t",
            Why = "test",
            Self = new PerceptionSelf(1, 0, 100, 100, "stand", "none", 0, 0, 0, 0),
            Place = new PerceptionPlace("TI", "area", "outdoor", null),
            Npcs = [],
            Mobs = [],
            Loot = new PerceptionLoot(0, -1),
            Quests = [],
            Grounds = [],
            Places = [],
            Plan = "hunt",
            Last10Min = new PerceptionLast10Min(0, 0, 0, 0),
            Failures = [],
        };
        var state = new QaAutonomousBrainPolicyState { DirectorSliceStallSignal = true };
        var goal = await service.TryRequestGoalAsync(ctx, snap, perception, new QaAutonomousBrainConfig(), state, CancellationToken.None);
        Assert.Null(goal);
    }

    sealed class TestDirectorBudget : IQaDirectorBudget
    {
        public bool TryAcquireCall(int maxCallsPerHour, long maxTokensPerHour, int maxCallsPerDay, long maxTokensPerDay, int estimatedTokens, out string? reason)
        {
            reason = null;
            return true;
        }

        public void RecordActualTokens(int promptTokens, int completionTokens)
        {
        }
    }
}