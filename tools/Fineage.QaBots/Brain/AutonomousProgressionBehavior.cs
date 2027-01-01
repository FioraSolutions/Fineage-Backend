using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Scenarios;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Brain;

/// <summary>
/// Deterministic autonomous grind loop composing Phase 2c behaviors (zero LLM).
/// </summary>
public sealed class AutonomousProgressionBehavior : IQaBehavior
{
    public const string NameConst = "autonomous_progression";

    public string Name => NameConst;

    static readonly AutonomousProgressionExecutor Executor = new();

    public async Task<QaActionResult> ExecuteAsync(QaBehaviorContext ctx, CancellationToken ct)
    {
        DateTimeOffset sliceEnd = DateTimeOffset.UtcNow + QaScenarioTiming.AutonomousSliceBudget(ctx.Scenario);
        var state = ctx.AutonomousState;
        try
        {
            return await Executor.RunSliceAsync(ctx, state, sliceEnd, ct);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new QaActionResult.Ok(AutonomousProgressionExecutor.SliceDetail);
        }
    }

    public static bool IsSliceContinuation(QaActionResult result) =>
        result is QaActionResult.Ok ok
        && string.Equals(ok.Detail, AutonomousProgressionExecutor.SliceDetail, StringComparison.Ordinal);
}