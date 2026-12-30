using Fineage.Net.Contract;
using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Invariants;

public sealed class RequestResponseInvariant : IQaInvariant
{
    public string Name => "RequestResponseInvariant";

    public IEnumerable<QaInvariantFinding> Check(QaBehaviorContext ctx, QaWorldSnapshot snapshot, DateTimeOffset now)
    {
        foreach (var pending in ctx.Channel.PendingCommands)
        {
            if (now - pending.SentAt <= pending.Budget)
                continue;
            yield return new QaInvariantFinding(
                Name,
                "command_timeout",
                $"{pending.Name} {pending.Detail} exceeded {pending.Budget.TotalSeconds:0}s",
                ctx.Bot.BotId,
                ctx.CurrentStepId,
                ctx.CurrentQuestIdForReport,
                Stuck: false,
                now);
        }

        var tracker = ctx.Bot.ObservationLog.Tracker;
        if (tracker.HasPending(NetOpcode.AttackRequest, now))
        {
            yield return new QaInvariantFinding(
                Name,
                "attack_pending",
                "AttackRequest still pending",
                ctx.Bot.BotId,
                ctx.CurrentStepId,
                ctx.CurrentQuestIdForReport,
                false,
                now);
        }
    }
}