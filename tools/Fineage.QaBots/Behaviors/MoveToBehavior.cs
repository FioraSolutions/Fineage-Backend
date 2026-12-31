using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Behaviors;

public sealed class MoveToBehavior : IQaBehavior
{
    public string Name => "waypoints";

    public async Task<QaActionResult> ExecuteAsync(QaBehaviorContext ctx, CancellationToken ct)
    {
        var path = ctx.CurrentStep?.Waypoints is { Count: > 0 } stepWps ? stepWps : ctx.Scenario.Waypoints;
        DateTimeOffset deadline = DateTimeOffset.UtcNow + ctx.CommandBudget;
        foreach (var wp in path)
        {
            TimeSpan remaining = deadline - DateTimeOffset.UtcNow;
            if (remaining <= TimeSpan.Zero)
                return new QaActionResult.Timeout("waypoints command budget exhausted before next hop");
            var result = await ctx.Channel.MoveToAsync(wp.X, wp.Y, wp.Z, remaining, ct);
            if (result is not QaActionResult.Ok)
                return result;
        }

        ctx.ProgressCounter++;
        return new QaActionResult.Ok("all waypoints visited");
    }
}