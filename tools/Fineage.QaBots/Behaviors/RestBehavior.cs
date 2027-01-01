using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Behaviors;

public sealed class RestBehavior : IQaBehavior
{
    public QaBehaviorActivityExpectation ActivityExpectation => QaBehaviorActivityExpectation.Passive;

    public string Name => "rest";

    public async Task<QaActionResult> ExecuteAsync(QaBehaviorContext ctx, CancellationToken ct)
    {
        var result = await ctx.Channel.SitRestAsync(ctx.CommandBudget + ctx.CommandBudget, ct);
        if (result is QaActionResult.Ok)
            ctx.ProgressCounter++;
        return result;
    }
}