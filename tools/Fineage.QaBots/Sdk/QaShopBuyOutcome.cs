using Fineage.LoadTest.Bot;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.QaBots.Behaviors;

namespace Fineage.QaBots.Sdk;

/// <summary>
/// Merchant buys deny via <see cref="NetOpcode.SystemMessage"/> (not <see cref="NetOpcode.Reject"/>).
/// Successful buys eventually fan <see cref="NetOpcode.InventoryUpdate"/> after economy commit.
/// </summary>
public static class QaShopBuyOutcome
{
    public static QaActionResult? TryAfterFrame(BotObservationLog log, int afterFrame)
    {
        int i = 0;
        foreach (var frame in log.Snapshot())
        {
            if (++i <= afterFrame)
                continue;

            if (frame.Opcode == NetOpcode.InventoryUpdate || frame.Opcode == NetOpcode.ItemList)
                return new QaActionResult.Ok("shop inventory update");

            if (frame.Opcode == NetOpcode.Reject)
            {
                string rejectCode = NetCodec.DecodeReject(frame.Payload).Code;
                return new QaActionResult.Refused(rejectCode ?? "reject", "shop buy rejected");
            }

            if (frame.Opcode != NetOpcode.SystemMessage)
                continue;

            var msg = NetCodec.DecodeSystemMessage(frame.Payload);
            if (msg.Id == ShopProtocol.TransactionComplete)
                return new QaActionResult.Ok("shop transaction complete");

            if (TryMapShopDeny(msg.Id, out string code))
                return new QaActionResult.Refused(code, msg.Text ?? $"shop system message {msg.Id}");
        }

        return null;
    }

    internal static bool TryMapShopDeny(int messageId, out string code)
    {
        code = messageId switch
        {
            ShopProtocol.NotEnoughAdena => "shop_not_enough_adena",
            ShopProtocol.WeightLimit => "shop_weight_limit",
            ShopProtocol.InventoryFull => "shop_inventory_full",
            ShopProtocol.Quantity => "shop_quantity",
            ShopProtocol.PocketLimit => "shop_pocket_limit",
            ShopProtocol.Ingredients => "shop_ingredients",
            ShopProtocol.NotTradable => "shop_not_tradable",
            ShopProtocol.OutOfStock => "shop_out_of_stock",
            ShopProtocol.WearUnavailable => "shop_wear_unavailable",
            _ => ""
        };
        return code.Length > 0;
    }
}