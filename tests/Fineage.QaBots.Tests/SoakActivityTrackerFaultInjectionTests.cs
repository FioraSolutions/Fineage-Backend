using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Invariants;
using Fineage.QaBots.Sdk;
using Fineage.QaBots.Tests.Supervisor;
using Xunit;

namespace Fineage.QaBots.Tests;

public sealed class SoakActivityTrackerFaultInjectionTests
{
    [Fact]
    public void Injected_stall_triggers_soak_activity_finding()
    {
        var time = new FakeTimeProvider();
        var tracker = new QaSharedActivityTracker();
        var ctx = TestCtx(progressCounter: 1, stepId: "roam");
        var stall = TimeSpan.FromSeconds(2);
        var snap = SnapshotAt(100, 200, level: 5);

        Assert.Empty(tracker.CheckInvariant(ctx, snap, stall, QaActivityTrackerMode.SoakActivity, time));

        time.Advance(stall);
        var hits = tracker.CheckInvariant(ctx, snap, stall, QaActivityTrackerMode.SoakActivity, time).ToList();
        Assert.Single(hits);
        Assert.Contains("no soak activity", hits[0].Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void Movement_resets_stall_timer()
    {
        var time = new FakeTimeProvider();
        var tracker = new QaSharedActivityTracker();
        var ctx = TestCtx(0, "a");
        var stall = TimeSpan.FromSeconds(5);

        tracker.CheckInvariant(ctx, SnapshotAt(0, 0, 1), stall, QaActivityTrackerMode.SoakActivity, time);
        time.Advance(TimeSpan.FromSeconds(2));
        Assert.Empty(tracker.CheckInvariant(ctx, SnapshotAt(80, 0, 1), stall, QaActivityTrackerMode.SoakActivity, time));
        time.Advance(TimeSpan.FromSeconds(2));
        Assert.Empty(tracker.CheckInvariant(ctx, SnapshotAt(80, 0, 1), stall, QaActivityTrackerMode.SoakActivity, time));
    }

    static QaBehaviorContext TestCtx(long progressCounter, string stepId)
    {
        var scenario = new Fineage.QaBots.Scenarios.QaScenario { Name = "t", ProgressStallSeconds = 30 };
        var load = new Fineage.LoadTest.Models.LoadScenario { BotCount = 1 };
        var stats = new Fineage.LoadTest.Bot.BotStats { BotId = 1 };
        var bot = new Fineage.LoadTest.Bot.FineageBotClient(load, 1, stats, new Fineage.LoadTest.Bot.BotPeerDirectory());
        var channel = new QaActionChannel(bot, new QaTraceRingBuffer());
        return new QaBehaviorContext(scenario, bot, channel, new Random(1), new QaInventoryLedger())
        {
            CurrentStepId = stepId,
            ProgressCounter = progressCounter
        };
    }

    static QaWorldSnapshot SnapshotAt(int x, int y, int level) =>
        new(
            1,
            x,
            y,
            0,
            100,
            100,
            50,
            50,
            level,
            0,
            0L,
            0,
            false,
            null,
            new QaEquippedSnapshot([], [], 0, level),
            [],
            DateTimeOffset.UtcNow);
}