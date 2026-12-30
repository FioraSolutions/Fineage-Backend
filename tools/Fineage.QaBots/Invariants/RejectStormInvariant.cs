using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Invariants;

public sealed class RejectStormInvariant : IQaInvariant
{
    public const int StormWindowSeconds = 12;
    public const int StormThreshold = 5;

    public string Name => "RejectStormInvariant";

    public IEnumerable<QaInvariantFinding> Check(QaBehaviorContext ctx, QaWorldSnapshot snapshot, DateTimeOffset now)
    {
        var allowed = ctx.AllowedRejectCodes;
        var windowStart = now - TimeSpan.FromSeconds(StormWindowSeconds);
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var (at, code) in ctx.Bot.ObservationLog.Tracker.RejectLog)
        {
            if (at < windowStart)
                continue;
            if (allowed.Contains(code, StringComparer.OrdinalIgnoreCase))
                continue;
            counts[code] = counts.GetValueOrDefault(code) + 1;
            if (counts[code] >= StormThreshold)
            {
                yield return new QaInvariantFinding(
                    Name,
                    "unexpected_reject_storm",
                    $"reject code {code} appeared {counts[code]} times in {StormWindowSeconds}s",
                    ctx.Bot.BotId,
                    ctx.CurrentStepId,
                    ctx.CurrentQuestIdForReport,
                    false,
                    now);
                yield break;
            }
        }
    }
}