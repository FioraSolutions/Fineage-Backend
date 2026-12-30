using Fineage.LoadTest.Bot;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Behaviors;

public sealed class EquipItemBehavior : IQaBehavior
{
    public const int HumanStarterWeaponItemId = 2369;

    public string Name => "equip";

    public async Task<QaActionResult> ExecuteAsync(QaBehaviorContext ctx, CancellationToken ct)
    {
        var snap = await ctx.Channel.ObserveAsync(ct);
        int? objectId = snap.Inventory.Bag
            .Where(e => e.ItemId != BotBagTracker.AdenaItemId)
            .OrderByDescending(e => e.ItemId == HumanStarterWeaponItemId)
            .ThenBy(e => e.ObjectId)
            .Select(e => (int?)e.ObjectId)
            .FirstOrDefault();

        if (objectId is null or <= 0)
        {
            foreach (var (oid, (itemId, _)) in ctx.Bot.Bag.Items)
            {
                if (itemId == BotBagTracker.AdenaItemId)
                    continue;
                objectId = oid;
                break;
            }
        }

        if (objectId is null or <= 0)
            return new QaActionResult.Refused("no_item", "no equippable inventory object found");

        var result = await ctx.Channel.UseItemAsync(objectId.Value, ctx.CommandBudget, ct);
        if (result is QaActionResult.Ok)
        {
            ctx.ProgressCounter++;
            ctx.Ledger.Note(QaInventoryChangeCause.UseItem, $"equip object={objectId.Value}");
        }

        return result;
    }
}