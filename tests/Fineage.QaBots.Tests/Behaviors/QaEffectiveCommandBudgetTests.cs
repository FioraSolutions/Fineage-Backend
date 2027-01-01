using Fineage.LoadTest.Bot;
using Fineage.LoadTest.Models;
using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Scenarios;
using Fineage.QaBots.Sdk;
using Fineage.QaBots.Tests.Supervisor;
using Xunit;

namespace Fineage.QaBots.Tests.Behaviors;

public sealed class QaEffectiveCommandBudgetTests
{
    [Fact]
    public void Effective_command_budget_caps_at_slice_deadline()
    {
        var time = new FakeTimeProvider();
        var scenario = new QaScenario { Name = "t", CommandTimeoutSeconds = 90 };
        var load = new LoadScenario { Name = "t", BotCount = 1 };
        var bot = new FineageBotClient(load, 0, new BotStats(), new BotPeerDirectory());
        var channel = new QaActionChannel(bot, new QaTraceRingBuffer());
        var ctx = new QaBehaviorContext(scenario, bot, channel, new Random(1), new QaInventoryLedger())
        {
            RunTime = time,
            ActionDeadline = time.GetUtcNow().AddSeconds(8),
        };

        Assert.True(ctx.EffectiveCommandBudget.TotalSeconds <= 8.5);
        Assert.True(ctx.EffectiveCommandBudget.TotalSeconds >= 7.5);
    }
}