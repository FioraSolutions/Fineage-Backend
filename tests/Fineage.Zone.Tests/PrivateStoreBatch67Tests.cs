using Fineage.Game;
using Fineage.Game.Economy;
using Fineage.Game.Services;
using Fineage.Game.Shops;
using Fineage.Protocol;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Batch 67 (#3007/#3008): private store edge cases and aCis Interlude C6 open guards beyond <see cref="NetPrivateStoreTests"/>.
/// </summary>
[Trait("Category", "Integration")]
public sealed class PrivateStoreBatch67Tests
{
    const int Scroll = 736;
    const int Harvester = 5125;
    const int FishingManual = 7561;

    static async Task<(NetTestKit Kit, ZoneSession Seller, ZoneEntity SellerEntity, ZoneSession Buyer, ZoneEntity BuyerEntity)> SellPairAsync()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (seller, sellerEntity) = await kit.EnterAsync(classId: 0);
        var (buyer, buyerEntity) = await kit.EnterAsync(classId: 1);
        return (kit, seller, sellerEntity, buyer, buyerEntity);
    }

    static ItemInstance Tradable(ZoneEntity player) =>
        player.Inventory!.Items.First(item =>
            !item.IsEquipped && item.Template.CanDropTradeStore && item.ItemId != ShopTrade.AdenaItemId && item.Count >= 1);

    static void GiveAdena(ZoneEntity player, long amount) => player.Inventory!.Add(ShopTrade.AdenaItemId, (int)amount);

    static async Task GiveTradablesAsync(NetTestKit kit, ZoneSession session, params int[] itemIds)
    {
        foreach (int itemId in itemIds)
            Assert.Null(await kit.World.TryGiveItemAsync(session, itemId, 1, CancellationToken.None));
    }

    static PrivateStoreSellRowMsg[] SellRows(ZoneEntity seller, int count, long price = 10)
    {
        var rows = seller.Inventory!.Items
            .Where(item => !item.IsEquipped && item.Template.CanDropTradeStore && item.ItemId != ShopTrade.AdenaItemId && item.Count >= 1)
            .Take(count)
            .Select(item => new PrivateStoreSellRowMsg { InventoryObjectId = item.ObjectId, Count = 1, Price = price })
            .ToArray();
        Assert.Equal(count, rows.Length);
        return rows;
    }

    [Fact]
    public async Task Buy_rejects_stale_price_after_seller_refreshes_listing()
    {
        var (kit, seller, sellerEntity, buyer, buyerEntity) = await SellPairAsync();
        var offered = Tradable(sellerEntity);
        const long firstPrice = 40;
        const long secondPrice = 55;

        Assert.Null(await kit.World.TrySetPrivateStoreSellAsync(seller, new SetPrivateStoreSellMsg
        {
            Items = [new PrivateStoreSellRowMsg { InventoryObjectId = offered.ObjectId, Count = 1, Price = firstPrice }]
        }, default));

        Assert.Null(await kit.World.TrySetPrivateStoreSellAsync(seller, new SetPrivateStoreSellMsg
        {
            Items = [new PrivateStoreSellRowMsg { InventoryObjectId = offered.ObjectId, Count = 1, Price = secondPrice }]
        }, default));

        GiveAdena(buyerEntity, 100);
        Assert.Equal(PrivateStoreProtocol.Item, await kit.World.TryPrivateStoreBuyAsync(buyer, new PrivateStoreBuyMsg
        {
            StoreObjectId = sellerEntity.ObjectId,
            Items = [new PrivateStoreSellRowMsg { InventoryObjectId = offered.ObjectId, Count = 1, Price = firstPrice }]
        }, default));
        Assert.Equal(PrivateStoreProtocol.TypeSell, sellerEntity.PrivateStoreType);
        Assert.DoesNotContain(kit.Ledger.Entries, e => e.Transaction.Kind == LedgerTxKind.StoreSale);
    }

    [Fact]
    public async Task Buy_rejects_stale_amount_after_seller_refreshes_stack_count()
    {
        var (kit, seller, sellerEntity, buyer, buyerEntity) = await SellPairAsync();
        sellerEntity.Inventory!.Add(Scroll, 5);
        int scrollOid = sellerEntity.Inventory.FindByItemId(Scroll)!.ObjectId;

        Assert.Null(await kit.World.TrySetPrivateStoreSellAsync(seller, new SetPrivateStoreSellMsg
        {
            Items = [new PrivateStoreSellRowMsg { InventoryObjectId = scrollOid, Count = 5, Price = 2 }]
        }, default));

        Assert.Null(await kit.World.TrySetPrivateStoreSellAsync(seller, new SetPrivateStoreSellMsg
        {
            Items = [new PrivateStoreSellRowMsg { InventoryObjectId = scrollOid, Count = 3, Price = 2 }]
        }, default));

        GiveAdena(buyerEntity, 100);
        Assert.Equal(PrivateStoreProtocol.Item, await kit.World.TryPrivateStoreBuyAsync(buyer, new PrivateStoreBuyMsg
        {
            StoreObjectId = sellerEntity.ObjectId,
            Items = [new PrivateStoreSellRowMsg { InventoryObjectId = scrollOid, Count = 5, Price = 2 }]
        }, default));
    }

    [Fact]
    public async Task Sell_slot_limits_match_dwarf_vs_other_races()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (elf, elfEntity) = await kit.EnterAsync(classId: 0, race: 0);
        await GiveTradablesAsync(kit, elf, Harvester, FishingManual);
        var over = SellRows(elfEntity, PrivateStoreProtocol.SellSlotsOther + 1);
        Assert.Equal(PrivateStoreProtocol.Limit, await kit.World.TrySetPrivateStoreSellAsync(elf, new SetPrivateStoreSellMsg { Items = over }, default));
        Assert.Equal(PrivateStoreProtocol.TypeNone, elfEntity.PrivateStoreType);

        Assert.Null(await kit.World.TrySetPrivateStoreSellAsync(elf, new SetPrivateStoreSellMsg
        {
            Items = over.Take(PrivateStoreProtocol.SellSlotsOther).ToArray()
        }, default));
        Assert.Equal(PrivateStoreProtocol.TypeSell, elfEntity.PrivateStoreType);
        await kit.World.TryPrivateStoreQuitAsync(elf, default);

        var (dwarf, dwarfEntity) = await kit.EnterAsync(classId: 54, race: PrivateStoreProtocol.DwarfRace);
        for (int i = 0; i < PrivateStoreProtocol.SellSlotsDwarf; i++)
            Assert.Null(await kit.World.TryGiveItemAsync(dwarf, Harvester, 1, CancellationToken.None));
        var dwarfRows = SellRows(dwarfEntity, PrivateStoreProtocol.SellSlotsDwarf);
        Assert.Null(await kit.World.TrySetPrivateStoreSellAsync(dwarf, new SetPrivateStoreSellMsg { Items = dwarfRows }, default));
        Assert.Equal(PrivateStoreProtocol.TypeSell, dwarfEntity.PrivateStoreType);
    }

    [Fact]
    public async Task Opening_a_store_is_refused_while_moving_in_combat_or_trading()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (seller, sellerEntity) = await kit.EnterAsync(classId: 0);
        var (peer, peerEntity) = await kit.EnterAsync(classId: 1);
        var offered = Tradable(sellerEntity);
        var row = new[] { new PrivateStoreSellRowMsg { InventoryObjectId = offered.ObjectId, Count = 1, Price = 10 } };

        kit.World.SetMoveActive(sellerEntity, true);
        Assert.Equal(PrivateStoreProtocol.Busy, await kit.World.TrySetPrivateStoreSellAsync(seller, new SetPrivateStoreSellMsg { Items = row }, default));
        kit.World.SetMoveActive(sellerEntity, false);

        long now = kit.Now.ToUnixTimeMilliseconds();
        sellerEntity.CombatUntilUnixMs = now + 60_000;
        Assert.Equal(PrivateStoreProtocol.Combat, await kit.World.TrySetPrivateStoreSellAsync(seller, new SetPrivateStoreSellMsg { Items = row }, default));
        sellerEntity.CombatUntilUnixMs = 0;

        sellerEntity.CastingUntilMs = now + 60_000;
        Assert.Equal(PrivateStoreProtocol.Combat, await kit.World.TrySetPrivateStoreSellAsync(seller, new SetPrivateStoreSellMsg { Items = row }, default));
        sellerEntity.CastingUntilMs = 0;

        Assert.Null(await kit.World.TryTradeRequestAsync(seller, new TradeRequestMsg { TargetObjectId = peerEntity.ObjectId }, default));
        Assert.Null(await kit.World.TryTradeAnswerAsync(peer, new TradeAnswerRequestMsg { RequestorObjectId = sellerEntity.ObjectId, Response = 1 }, default));
        Assert.Equal(PrivateStoreProtocol.Busy, await kit.World.TrySetPrivateStoreSellAsync(seller, new SetPrivateStoreSellMsg { Items = row }, default));
        await kit.World.TryTradeDoneAsync(seller, new TradeDoneRequestMsg { Response = 0 }, default);
        await kit.World.TryTradeDoneAsync(peer, new TradeDoneRequestMsg { Response = 0 }, default);
    }

    [Fact]
    public async Task Buy_refuses_when_buyer_bag_has_no_free_slot()
    {
        var (kit, seller, sellerEntity, buyer, buyerEntity) = await SellPairAsync();
        var offered = Tradable(sellerEntity);
        int limit = WarehouseRules.InventorySlots(buyerEntity.Race);
        int need = limit - buyerEntity.Inventory!.Items.Count;
        buyerEntity.Inventory.Add(FishingManual, need);
        Assert.Equal(limit, buyerEntity.Inventory.Items.Count);

        Assert.Null(await kit.World.TrySetPrivateStoreSellAsync(seller, new SetPrivateStoreSellMsg
        {
            Items = [new PrivateStoreSellRowMsg { InventoryObjectId = offered.ObjectId, Count = 1, Price = 5 }]
        }, default));
        GiveAdena(buyerEntity, 50);

        Assert.Equal(PrivateStoreProtocol.Slots, await kit.World.TryPrivateStoreBuyAsync(buyer, new PrivateStoreBuyMsg
        {
            StoreObjectId = sellerEntity.ObjectId,
            Items = [new PrivateStoreSellRowMsg { InventoryObjectId = offered.ObjectId, Count = 1, Price = 5 }]
        }, default));
        Assert.DoesNotContain(kit.Ledger.Entries, e => e.Transaction.Kind == LedgerTxKind.StoreSale);
    }

    [Fact]
    public async Task Buy_refuses_when_buyer_cannot_carry_weight()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled,
            weights: new ItemWeights(new Dictionary<int, int> { [Harvester] = 999_999 }));
        var (seller, sellerEntity) = await kit.EnterAsync(classId: 0);
        var (buyer, buyerEntity) = await kit.EnterAsync(classId: 1);

        Assert.Null(await kit.World.TryGiveItemAsync(seller, Harvester, 1, CancellationToken.None));
        var heavy = sellerEntity.Inventory!.Items.Single(i => i.ItemId == Harvester);

        Assert.Null(await kit.World.TrySetPrivateStoreSellAsync(seller, new SetPrivateStoreSellMsg
        {
            Items = [new PrivateStoreSellRowMsg { InventoryObjectId = heavy.ObjectId, Count = 1, Price = 1 }]
        }, default));
        GiveAdena(buyerEntity, 10);

        Assert.Equal(PrivateStoreProtocol.Weight, await kit.World.TryPrivateStoreBuyAsync(buyer, new PrivateStoreBuyMsg
        {
            StoreObjectId = sellerEntity.ObjectId,
            Items = [new PrivateStoreSellRowMsg { InventoryObjectId = heavy.ObjectId, Count = 1, Price = 1 }]
        }, default));
    }
}