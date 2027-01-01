using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Behaviors;

public sealed class RelogBehavior : IQaBehavior
{
    public string Name => "relog";

    public async Task<QaActionResult> ExecuteAsync(QaBehaviorContext ctx, CancellationToken ct)
    {
        ctx.PreRelogSnapshot = await ctx.Channel.ObserveAsync(ct);
        var budget = TimeSpan.FromSeconds(Math.Max(20, ctx.Scenario.CommandTimeoutSeconds * 2));
        var result = await ctx.Channel.RelogAsync(budget, ct);
        if (result is QaActionResult.Ok)
        {
            var after = await ctx.Channel.ObserveAsync(ct);
            ctx.LifeReview.NoteRelog(ctx, after, ctx.RunTime);
            ctx.ProgressCounter++;
            ctx.Ledger.Note(QaInventoryChangeCause.RelogVerified, "relog handshake completed");
        }

        return result;
    }
}