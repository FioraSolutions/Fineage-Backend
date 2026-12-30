using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Invariants;

public sealed class SoakProgressInvariant : IQaInvariant
{
    readonly SoakActivityTracker _tracker = new();

    public string Name => "SoakProgressInvariant";

    public IEnumerable<QaInvariantFinding> Check(QaBehaviorContext ctx, QaWorldSnapshot snapshot, DateTimeOffset now)
    {
        var stall = TimeSpan.FromSeconds(ctx.Scenario.ProgressStallSeconds);
        foreach (var hit in _tracker.Record(
                     ctx.Bot.BotId,
                     ctx.ProgressCounter,
                     snapshot,
                     stall,
                     now,
                     ctx.CurrentStepId))
        {
            yield return new QaInvariantFinding(
                Name,
                "soak_progress_stall",
                hit.Detail,
                hit.BotId,
                hit.StepId,
                ctx.CurrentQuestIdForReport,
                Stuck: true,
                now);
        }
    }
}