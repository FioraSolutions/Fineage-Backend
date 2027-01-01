using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Behaviors;

public sealed class LootGroundBehavior : IQaBehavior
{
    public string Name => "loot";

    public async Task<QaActionResult> ExecuteAsync(QaBehaviorContext ctx, CancellationToken ct)
    {
        if (ctx.Channel is not QaActionChannel channel)
            return new QaActionResult.ConfigurationError("motor_arbiter", "loot requires QaActionChannel");

        int picked = await channel.Motors.RunLootAsync(ct);
        if (picked > 0)
        {
            ctx.ProgressCounter++;
            ctx.Ledger.Note(QaInventoryChangeCause.Loot, $"pickup count={picked}");
            return new QaActionResult.Ok($"picked {picked} ground drops");
        }

        return new QaActionResult.Timeout("no ground loot picked up");
    }
}