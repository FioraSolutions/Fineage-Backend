using Fineage.QaBots.Oracle;
using Fineage.QaBots.Scenarios;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Behaviors;

/// <summary>
/// Fight mobs from <see cref="HuntingGroundCatalog"/> until <see cref="QaScenarioStep.TargetLevel"/> or scenario duration.
/// </summary>
public sealed class GrindHuntingGroundBehavior : IQaBehavior
{
    public const int MaxRefusedAttackRetries = 3;

    public string Name => "grind_hunting_ground";

    public async Task<QaActionResult> ExecuteAsync(QaBehaviorContext ctx, CancellationToken ct)
    {
        var snap = await ctx.Channel.ObserveAsync(ct);
        string? groundId = ctx.CurrentStep?.HuntingGroundId ?? ctx.Scenario.HuntingGroundId;
        var ground = HuntingGroundSelector.SelectForLevel(snap.Level, groundId);
        int mobId = HuntingGroundSelector.PrimaryMobId(ground);

        int target = ctx.CurrentStep?.TargetLevel ?? ctx.Scenario.TargetLevel ?? ground.MaxPlayerLevel;
        DateTimeOffset deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(ctx.Scenario.DurationSeconds);
        var fight = new FightNpcBehavior();

        while (DateTimeOffset.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            snap = await ctx.Channel.ObserveAsync(ct);
            if (snap.Level >= target)
            {
                ctx.ProgressCounter++;
                return new QaActionResult.Ok(
                    $"level {snap.Level} >= {target} in band {ground.Id} (mob {mobId})");
            }

            var priorStep = ctx.CurrentStep;
            ctx.CurrentStep = new QaScenarioStep { FightNpcTemplateId = mobId };
            try
            {
                int refusedStreak = 0;
                while (refusedStreak < MaxRefusedAttackRetries)
                {
                    var result = await fight.ExecuteAsync(ctx, ct);
                    if (result is QaActionResult.Refused)
                    {
                        refusedStreak++;
                        if (refusedStreak >= MaxRefusedAttackRetries)
                            return result;
                        await Task.Delay(400, ct);
                        continue;
                    }

                    break;
                }
            }
            finally
            {
                ctx.CurrentStep = priorStep;
            }
        }

        snap = await ctx.Channel.ObserveAsync(ct);
        if (snap.Level >= target)
            return new QaActionResult.Ok($"level {snap.Level} >= {target} in band {ground.Id}");
        return new QaActionResult.Timeout(
            $"level {snap.Level} < target {target} in band {ground.Id} before duration ended");
    }
}