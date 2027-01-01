using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Brain;
using Fineage.QaBots.Perception;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Director;

public interface IQaDirectorHost
{
    ValueTask<QaDirectorGoal?> TryRequestGoalAsync(
        QaBehaviorContext ctx,
        QaWorldSnapshot snap,
        BotPerceptionSnapshot perception,
        QaAutonomousBrainConfig config,
        QaAutonomousBrainPolicyState state,
        CancellationToken ct);
}

public sealed class NullQaDirectorHost : IQaDirectorHost
{
    public static readonly NullQaDirectorHost Instance = new();

    public ValueTask<QaDirectorGoal?> TryRequestGoalAsync(
        QaBehaviorContext ctx,
        QaWorldSnapshot snap,
        BotPerceptionSnapshot perception,
        QaAutonomousBrainConfig config,
        QaAutonomousBrainPolicyState state,
        CancellationToken ct) =>
        ValueTask.FromResult<QaDirectorGoal?>(null);
}