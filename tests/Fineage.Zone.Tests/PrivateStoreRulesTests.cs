using Fineage.Game.Shops;
using Fineage.Protocol;
using Fineage.Zone.Trade;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class PrivateStoreRulesTests
{
    [Fact]
    public void Row_shape_and_adena_line_guards()
    {
        Assert.Equal(PrivateStoreProtocol.Item, PrivateStoreRules.SellRowShapeError(0, 1, 1));
        Assert.Null(PrivateStoreRules.SellRowShapeError(1, 0, 2));
        Assert.Equal(PrivateStoreProtocol.Item, PrivateStoreRules.BuyRowShapeError(1, 1, 0));
        Assert.Equal(PrivateStoreProtocol.Adena, PrivateStoreRules.AdenaLineError(ShopTrade.MaxAdena, 2, 0));
        Assert.Null(PrivateStoreRules.AdenaLineError(10, 3, 0));
        Assert.Equal(PrivateStoreProtocol.Adena, PrivateStoreRules.AdenaLineError(long.MaxValue, 2, 0));
    }

    [Fact]
    public void TryAddLine_accumulates_with_overflow_guards()
    {
        long total = ShopTrade.MaxAdena - 5;
        Assert.Equal(PrivateStoreProtocol.Adena, PrivateStoreRules.TryAddLine(ref total, 3, 2));
        total = 0;
        Assert.Null(PrivateStoreRules.TryAddLine(ref total, 1_000, 1_000_000));
        Assert.Equal(1_000_000_000L, total);
        total = 0;
        Assert.Equal(PrivateStoreProtocol.Adena, PrivateStoreRules.TryAddLine(ref total, long.MaxValue, 4));
    }

    [Fact]
    public void Duplicate_inventory_object_id_in_batch()
    {
        Assert.Equal(PrivateStoreProtocol.Item, PrivateStoreRules.DuplicateInventoryObjectIdError(true));
        Assert.Null(PrivateStoreRules.DuplicateInventoryObjectIdError(false));
    }

    [Fact]
    public void Sell_stock_rejects_adena_and_bad_counts()
    {
        Assert.Equal(
            PrivateStoreProtocol.Item,
            PrivateStoreRules.SellStockError(true, false, true, true, 1, 5, ShopTrade.AdenaItemId));
        Assert.Equal(
            PrivateStoreProtocol.Item,
            PrivateStoreRules.SellStockError(true, false, true, false, 2, 2, itemId: 1060));
        Assert.Null(PrivateStoreRules.SellStockError(true, false, true, true, 2, 5, itemId: 1060));
    }
}
