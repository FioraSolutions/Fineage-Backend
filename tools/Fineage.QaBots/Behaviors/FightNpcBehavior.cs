using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Behaviors;

public sealed class FightNpcBehavior : IQaBehavior
{
    public const int MeleePickRange = 450;
    public const int EngageMoveRange = 140;

    public string Name => "fight";

    public async Task<QaActionResult> ExecuteAsync(QaBehaviorContext ctx, CancellationToken ct)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(ctx.Scenario.DurationSeconds);
        while (DateTimeOffset.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (ctx.Bot.Stats.Disconnected)
                return new QaActionResult.Refused("disconnect", "zone session closed during fight step");

            int? fightTemplate = ctx.CurrentStep?.FightNpcTemplateId ?? ctx.Scenario.FightNpcTemplateId;
            if (!ctx.Bot.ObservationLog.TryPickAttackTarget(
                    fightTemplate,
                    MeleePickRange,
                    out int target))
            {
                await Task.Delay(250, ct);
                continue;
            }

            if (ctx.Bot.ObservationLog.TryGetEntityPosition(target, out int tx, out int ty, out int tz))
            {
                var self = await ctx.Channel.ObserveAsync(ct);
                if (Distance(self.X, self.Y, tx, ty) > EngageMoveRange)
                {
                    var move = await ctx.Channel.MoveToAsync(
                        tx, ty, tz, ctx.CommandBudget, ct, arrivalRadius: EngageMoveRange);
                    if (move is QaActionResult.Refused)
                        return move;
                }
            }

            int killsBefore = ctx.Bot.ObservationLog.Tracker.KillsBySelf;
            var result = await ctx.Channel.AttackUntilKillAsync(target, ctx.CommandBudget, ct);
            if (result is QaActionResult.Refused)
                return result;

            if (ctx.Bot.ObservationLog.Tracker.KillsBySelf > killsBefore)
            {
                ctx.ProgressCounter++;
                ctx.Ledger.Note(QaInventoryChangeCause.Loot, "kill completed");
                return new QaActionResult.Ok("npc kill confirmed");
            }

            if (result is QaActionResult.Timeout)
                await Task.Delay(400, ct);
        }

        return new QaActionResult.Timeout("fight step did not score a kill before scenario duration");
    }

    static int Distance(int x1, int y1, int x2, int y2)
    {
        long dx = x1 - x2;
        long dy = y1 - y2;
        return (int)Math.Sqrt(dx * dx + dy * dy);
    }
}