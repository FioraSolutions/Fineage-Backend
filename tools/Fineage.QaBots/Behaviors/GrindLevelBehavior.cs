using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Behaviors;

/// <summary>Fight nearby mobs until the bot reaches <see cref="QaScenarioStep.TargetLevel"/> or scenario duration.</summary>
public sealed class GrindLevelBehavior : IQaBehavior
{
    public string Name => "grind_level";

    public async Task<QaActionResult> ExecuteAsync(QaBehaviorContext ctx, CancellationToken ct)
    {
        int target = ctx.CurrentStep?.TargetLevel ?? ctx.Scenario.TargetLevel ?? 9;
        DateTimeOffset deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(ctx.Scenario.DurationSeconds);
        var fight = new FightNpcBehavior();

        while (DateTimeOffset.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            var snap = await ctx.Channel.ObserveAsync(ct);
            if (snap.Level >= target)
            {
                ctx.ProgressCounter++;
                return new QaActionResult.Ok($"level {snap.Level} >= {target}");
            }

            var result = await fight.ExecuteAsync(ctx, ct);
            if (result is QaActionResult.Refused)
                return result;
        }

        var final = await ctx.Channel.ObserveAsync(ct);
        if (final.Level >= target)
            return new QaActionResult.Ok($"level {final.Level} >= {target}");
        return new QaActionResult.Timeout($"level {final.Level} < target {target} before duration ended");
    }
}