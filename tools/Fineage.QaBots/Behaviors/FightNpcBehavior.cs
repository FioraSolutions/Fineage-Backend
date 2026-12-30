using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Behaviors;

public sealed class FightNpcBehavior : IQaBehavior
{
    public const int MeleePickRange = 450;

    public string Name => "fight";

    public async Task<QaActionResult> ExecuteAsync(QaBehaviorContext ctx, CancellationToken ct)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(ctx.Scenario.DurationSeconds);
        while (DateTimeOffset.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (!ctx.Bot.ObservationLog.TryPickAttackTarget(
                    ctx.Scenario.FightNpcTemplateId,
                    MeleePickRange,
                    out int target))
            {
                await Task.Delay(250, ct);
                continue;
            }

            var result = await ctx.Channel.AttackAsync(target, ctx.CommandBudget, ct);
            if (result is QaActionResult.Ok && ctx.Bot.ObservationLog.Tracker.KillsBySelf > 0)
            {
                ctx.ProgressCounter++;
                ctx.Ledger.Note(QaInventoryChangeCause.Loot, "kill completed");
                return new QaActionResult.Ok("npc kill confirmed");
            }

            if (result is QaActionResult.Refused)
                await Task.Delay(300, ct);
        }

        return new QaActionResult.Timeout("fight step did not score a kill before scenario duration");
    }
}