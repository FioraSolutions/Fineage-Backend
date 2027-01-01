using Fineage.LoadTest.Bot;
using Fineage.QaBots.Invariants;
using Fineage.QaBots.Scenarios;
using Fineage.QaBots.Sdk;
using Fineage.QaBots.Supervisor.LifeReview;

namespace Fineage.QaBots.Behaviors;

public sealed class QaBehaviorContext
{
    public QaBehaviorContext(
        QaScenario scenario,
        FineageBotClient bot,
        IQaActionChannel channel,
        Random rng,
        QaInventoryLedger ledger,
        QaLifeReviewInterval? lifeReviewInterval = null)
    {
        Scenario = scenario;
        Bot = bot;
        Channel = channel;
        Rng = rng;
        Ledger = ledger;
        CommandBudget = TimeSpan.FromSeconds(Math.Max(1, scenario.CommandTimeoutSeconds));
        var interval = lifeReviewInterval?.Duration ?? QaLifeReviewInterval.DefaultDuration;
        LifeReview = new QaLifeReviewTracker(interval);
    }

    public QaScenario Scenario { get; }
    public FineageBotClient Bot { get; }
    public IQaActionChannel Channel { get; }
    public Random Rng { get; }
    public QaInventoryLedger Ledger { get; }
    public TimeSpan CommandBudget { get; }
    public long ProgressCounter { get; set; }
    public long ExpBeforeStep { get; set; }
    public int LevelBeforeStep { get; set; }
    public QaWorldSnapshot? PreRelogSnapshot { get; set; }
    public string CurrentStepId { get; set; } = "";
    public QaScenarioStep? CurrentStep { get; set; }
    public string? CurrentQuestIdForReport => CurrentStep?.QuestId?.ToString();
    public HashSet<string> AllowedRejectCodes { get; } = new(StringComparer.OrdinalIgnoreCase);

    public int BotClassId => QaScenarioFleet.ResolveBot(Scenario, Bot.BotId).ClassId;

    public IReadOnlyList<QaBehaviorContext> Fleet { get; set; } = [];
    public string RunId { get; set; } = "";

    public TimeProvider RunTime { get; set; } = TimeProvider.System;

    public QaSharedActivityTracker ActivityTracker { get; } = new();

    public QaHighSignalRingBuffer HighSignal { get; } = new();

    public QaHighSignalTap HighSignalTap { get; } = new();

    public QaLifeReviewTracker LifeReview { get; }

    readonly Queue<DateTimeOffset> _recentDeathMarks = new();

    public void NoteDeathsSeen(int deathsSeen, TimeProvider time)
    {
        int previous = DeathsSeenBaseline;
        for (int i = previous; i < deathsSeen; i++)
            _recentDeathMarks.Enqueue(time.GetUtcNow());
        DeathsSeenBaseline = deathsSeen;
    }

    public int DeathsSeenBaseline { get; private set; }

    public int RecentDeathCount(TimeSpan window, TimeProvider time)
    {
        DateTimeOffset cutoff = time.GetUtcNow() - window;
        while (_recentDeathMarks.Count > 0 && _recentDeathMarks.Peek() < cutoff)
            _recentDeathMarks.Dequeue();
        return _recentDeathMarks.Count;
    }

    public QaBehaviorContext? Peer(int botId)
    {
        foreach (var ctx in Fleet)
        {
            if (ctx.Bot.BotId == botId)
                return ctx;
        }

        return null;
    }

    public QaActionChannel PartyClanChannel => (QaActionChannel)Channel;
}