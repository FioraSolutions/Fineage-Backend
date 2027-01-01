using Fineage.Game.Shops;
using Fineage.Protocol;
using Fineage.Zone.Inventory;

namespace Fineage.Zone.Trade;

/// <summary>Pure private-store listing checks (row shape, adena caps). World still owns bag ownership.</summary>
public static class PrivateStoreRules
{
    /// <summary>Basic client row shape before bag lookups.</summary>
    public static string? SellRowShapeError(long count, long price, int inventoryObjectId)
    {
        if (count < 1 || price < 0 || inventoryObjectId < 1)
            return PrivateStoreProtocol.Item;
        return null;
    }

    /// <summary>Reject a client line that repeats a batch key (inventory object id or buy-list item id) in one request.</summary>
    public static string? DuplicateBatchLineError(bool keyAlreadyInBatch) =>
        InventoryBatchRules.DuplicateObjectIdLineError(keyAlreadyInBatch, PrivateStoreProtocol.Item);

    public static string? DuplicateInventoryObjectIdError(bool objectIdAlreadyInBatch) =>
        DuplicateBatchLineError(objectIdAlreadyInBatch);

    /// <summary>Basic buy-wish row shape before catalog lookups.</summary>
    public static string? BuyRowShapeError(long count, long price, int itemId)
    {
        if (count < 1 || price < 0 || itemId < 1)
            return PrivateStoreProtocol.Item;
        return null;
    }

    /// <summary>Refuse non-stackable multi-count or adena-as-merchandise.</summary>
    public static string? SellStockError(bool found, bool equipped, bool canDropTradeStore, bool stackable, long count, long available, int itemId, bool augmented = false)
    {
        if (!found || equipped || !canDropTradeStore || available < count || augmented)
            return PrivateStoreProtocol.Item;
        if (!stackable && count != 1)
            return PrivateStoreProtocol.Item;
        if (itemId == ShopTrade.AdenaItemId)
            return PrivateStoreProtocol.Item;
        return null;
    }

    /// <summary>Line price and running total vs <see cref="ShopTrade.MaxAdena"/>.</summary>
    public static string? AdenaLineError(long price, long count, long runningTotal)
    {
        try
        {
            long line = checked(price * count);
            if (line > ShopTrade.MaxAdena)
                return PrivateStoreProtocol.Adena;
            long next = checked(runningTotal + line);
            if (next > ShopTrade.MaxAdena)
                return PrivateStoreProtocol.Adena;
            return null;
        }
        catch (OverflowException)
        {
            return PrivateStoreProtocol.Adena;
        }
    }

    /// <summary>Add one priced line to a purchase total; returns <see cref="PrivateStoreProtocol.Adena"/> on overflow or cap.</summary>
    public static string? TryAddLine(ref long runningTotal, long price, long count)
    {
        if (AdenaLineError(price, count, runningTotal) is { } error)
            return error;
        runningTotal = checked(runningTotal + price * count);
        return null;
    }
}
