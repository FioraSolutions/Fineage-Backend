using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Invariants;

public sealed class ProgressInvariant : IQaInvariant
{
    readonly Dictionary<int, (long Progress, DateTimeOffset At)> _last = new();

    public string Name => "ProgressInvariant";

    public IEnumerable<QaInvariantFinding> Check(QaBehaviorContext ctx, QaWorldSnapshot snapshot, DateTimeOffset now)
    {
        int bot = ctx.Bot.BotId;
        if (!_last.TryGetValue(bot, out var prev))
        {
            _last[bot] = (ctx.ProgressCounter, now);
            yield break;
        }

        if (ctx.ProgressCounter > prev.Progress)
        {
            _last[bot] = (ctx.ProgressCounter, now);
            yield break;
        }

        var stall = TimeSpan.FromSeconds(ctx.Scenario.ProgressStallSeconds);
        if (now - prev.At < stall)
            yield break;

        yield return new QaInvariantFinding(
            Name,
            "progress_stall",
            $"no progress for {stall.TotalSeconds:0}s at step {ctx.CurrentStepId}; {QaStepDiagnostics.Describe(ctx)}",
            bot,
            ctx.CurrentStepId,
            ctx.CurrentQuestIdForReport,
            Stuck: true,
            now);
        _last[bot] = (ctx.ProgressCounter, now);
    }
}