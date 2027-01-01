using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Behaviors;

public sealed class AssertPersistedBehavior : IQaBehavior
{
    public QaBehaviorActivityExpectation ActivityExpectation => QaBehaviorActivityExpectation.Passive;

    public string Name => "assert_persisted";

    public Task<QaActionResult> ExecuteAsync(QaBehaviorContext ctx, CancellationToken ct)
    {
        if (ctx.PreRelogSnapshot is null)
            return Task.FromResult<QaActionResult>(new QaActionResult.Refused("no_baseline", "relog step did not capture baseline"));

        var after = QaWorldProjector.Project(ctx.Bot);
        if (!InventoryPersistence.Match(ctx.PreRelogSnapshot, after, out string? detail))
            return Task.FromResult<QaActionResult>(new QaActionResult.Refused("persistence_mismatch", detail!));

        ctx.Ledger.Note(QaInventoryChangeCause.RelogVerified, "inventory matched after relog");
        ctx.ProgressCounter++;
        return Task.FromResult<QaActionResult>(new QaActionResult.Ok("persistence verified"));
    }
}