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
            ctx.ProgressCounter++;
            ctx.Ledger.Note(QaInventoryChangeCause.RelogVerified, "relog handshake completed");
        }

        return result;
    }
}