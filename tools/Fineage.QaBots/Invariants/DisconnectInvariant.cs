using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Invariants;

public sealed class DisconnectInvariant : IQaInvariant
{
    public string Name => "DisconnectInvariant";

    public IEnumerable<QaInvariantFinding> Check(QaBehaviorContext ctx, QaWorldSnapshot snapshot, DateTimeOffset now)
    {
        if (ctx.Bot.Stats.Disconnected)
        {
            yield return new QaInvariantFinding(
                Name,
                "unexpected_disconnect",
                "bot session disconnected during soak",
                ctx.Bot.BotId,
                ctx.CurrentStepId,
                ctx.CurrentQuestIdForReport,
                Stuck: true,
                now);
        }
    }

    public static IEnumerable<QaInvariantFinding> CheckFleet(IEnumerable<QaBehaviorContext> contexts, DateTimeOffset now)
    {
        foreach (var ctx in contexts)
        {
            foreach (var finding in new DisconnectInvariant().Check(ctx, MinimalSnapshot(), now))
                yield return finding;
        }
    }

    static QaWorldSnapshot MinimalSnapshot() =>
        new(
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0L,
            0,
            false,
            null,
            new QaEquippedSnapshot([], [], 0, 0),
            [],
            DateTimeOffset.UtcNow);
}