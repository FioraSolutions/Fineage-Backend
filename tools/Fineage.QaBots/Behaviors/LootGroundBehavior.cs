using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Behaviors;

public sealed class LootGroundBehavior : IQaBehavior
{
    public string Name => "loot";

    public async Task<QaActionResult> ExecuteAsync(QaBehaviorContext ctx, CancellationToken ct)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow + ctx.CommandBudget + ctx.CommandBudget;
        long adenaBefore = ctx.Bot.Bag.Adena;
        long itemsBefore = ctx.Bot.Bag.Items.Count;
        while (DateTimeOffset.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            int? ground = ctx.Bot.ObservationLog.TryPickNearestGroundItem(ctx.Bot.SelfObjectId, maxRange: 400);
            if (ground is null or <= 0)
            {
                await Task.Delay(200, ct);
                continue;
            }

            var result = await ctx.Channel.PickupAsync(ground.Value, ctx.CommandBudget, ct);
            if (result is QaActionResult.Ok)
            {
                ctx.ProgressCounter++;
                ctx.Ledger.Note(QaInventoryChangeCause.Loot, $"pickup ground={ground.Value}");
                return result;
            }

            if (result is QaActionResult.Refused)
                await Task.Delay(200, ct);
        }

        if (ctx.Bot.Bag.Adena > adenaBefore || ctx.Bot.Bag.Items.Count > itemsBefore)
        {
            ctx.ProgressCounter++;
            ctx.Ledger.Note(QaInventoryChangeCause.Loot, "inventory grew before ground pickup");
            return new QaActionResult.Ok("inventory grew without explicit pickup ack");
        }

        return new QaActionResult.Timeout("no ground loot picked up");
    }
}