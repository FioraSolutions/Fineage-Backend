using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Behaviors;

public sealed class MoveToBehavior : IQaBehavior
{
    public string Name => "waypoints";

    public async Task<QaActionResult> ExecuteAsync(QaBehaviorContext ctx, CancellationToken ct)
    {
        foreach (var wp in ctx.Scenario.Waypoints)
        {
            var result = await ctx.Channel.MoveToAsync(wp.X, wp.Y, wp.Z, ctx.CommandBudget, ct);
            if (result is not QaActionResult.Ok)
                return result;
        }

        ctx.ProgressCounter++;
        return new QaActionResult.Ok("all waypoints visited");
    }
}