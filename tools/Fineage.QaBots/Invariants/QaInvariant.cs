using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Invariants;

public sealed record QaInvariantFinding(
    string Invariant,
    string ErrorCode,
    string Summary,
    int BotId,
    string? StepId,
    string? QuestId,
    bool Stuck,
    DateTimeOffset At);

public interface IQaInvariant
{
    string Name { get; }
    IEnumerable<QaInvariantFinding> Check(QaBehaviorContext ctx, QaWorldSnapshot snapshot, DateTimeOffset now);
}