using Fineage.Accounts;
using Fineage.Game;
using Fineage.Testing;
using Fineage.Game.Economy;
using Fineage.Protocol;
using Fineage.Zone.Augmentation;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>P0-4 PR B: trade commit re-validates offer eligibility and rolls back both bags on a failed settlement.</summary>
public sealed class TradeCommitEligibilityTests
{
    const int Adena = 57;
    static bool Offerable(ItemInstance item) =>
        !item.IsEquipped && item.Template.CanDropTradeStore && item.Count >= 1 && !AugmentationRules.IsAugmented(item);

    public TradeCommitEligibilityTests()
    {
        var catalog = AugmentationCatalog.LoadDefault();
        AugmentationRules.BindCatalog(catalog);
        Assert.True(catalog.IsLoaded, "data/augmentation must load in the test host");
    }

    [Fact]
    public async Task Augmenting_between_confirm_and_settle_rejects_without_ledger_or_persist_change()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (seller, sellerEntity) = await kit.EnterAsync(classId: 0);
        var (buyer, buyerEntity) = await kit.EnterAsync(classId: 1);
        Assert.Null(await kit.World.TryGiveItemAsync(buyer, Adena, 300, default));
        var piece = sellerEntity.Inventory!.Items.First(Offerable);
        var adena = buyerEntity.Inventory!.Items.Single(item => item.ItemId == Adena);
        long buyerAdenaBefore = buyerEntity.Inventory.CountOf(Adena);
        int pieceObjectId = piece.ObjectId;
        var sellerStoredBefore = kit.Store.FindById(seller.Account, seller.ObjectId)!.Items!;
        var buyerStoredBefore = kit.Store.FindById(buyer.Account, buyer.ObjectId)!.Items!;

        await OpenAsync(kit, seller, buyer, sellerEntity);
        Assert.Null(await kit.World.TryTradeAddItemAsync(
            seller, new TradeAddItemRequestMsg { InventoryObjectId = piece.ObjectId, Count = 1 }, default));
        Assert.Null(await kit.World.TryTradeAddItemAsync(
            buyer, new TradeAddItemRequestMsg { InventoryObjectId = adena.ObjectId, Count = 100 }, default));
        Assert.Null(await kit.World.TryTradeDoneAsync(seller, new TradeDoneRequestMsg { Response = 1 }, default));

        sellerEntity.Inventory.SetAugmentation(piece, 3, 4);
        Assert.True(AugmentationRules.IsAugmented(piece));

        Assert.Null(await kit.World.TryTradeDoneAsync(buyer, new TradeDoneRequestMsg { Response = 1 }, default));

        Assert.Equal(buyerAdenaBefore, buyerEntity.Inventory.CountOf(Adena));
        Assert.Contains(sellerEntity.Inventory.Items, item => item.ObjectId == pieceObjectId);
        Assert.DoesNotContain(buyerEntity.Inventory.Items, item => item.ObjectId == pieceObjectId);
        Assert.Equal(sellerStoredBefore, kit.Store.FindById(seller.Account, seller.ObjectId)!.Items!);
        Assert.Equal(buyerStoredBefore, kit.Store.FindById(buyer.Account, buyer.ObjectId)!.Items!);
        Assert.DoesNotContain(kit.Ledger.Entries, entry => entry.Transaction.Kind == LedgerTxKind.TradeSettle);
    }

    [Fact]
    public async Task Journal_rejection_after_transfer_restores_bags_and_persisted_rows()
    {
        var journal = new RejectTradeSettleJournal();
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, ledgerJournal: journal);
        bench.World.StartCharacterSnapshots();
        try
        {
            var seller = await bench.EnterAsync("jrs", "JrSeller");
            var buyer = await bench.EnterAsync("jrb", "JrBuyer");
            Assert.Null(await bench.World.TryGiveItemAsync(buyer.Session, Adena, 500, default));
            var piece = seller.Inventory.Items.First(item => Offerable(item) && !item.Template.Stackable);
            int buyerAdena = buyer.Slot(Adena);

            var sellerRows = CharacterInventory.Rows(seller.Inventory);
            var buyerRows = CharacterInventory.Rows(buyer.Inventory);
            var sellerSaved = seller.Saved();
            var buyerSaved = buyer.Saved();

            Assert.Null(await bench.World.TryTradeRequestAsync(
                seller.Session, new TradeRequestMsg { TargetObjectId = buyer.ObjectId }, default));
            Assert.Null(await bench.World.TryTradeAnswerAsync(
                buyer.Session, new TradeAnswerRequestMsg { RequestorObjectId = seller.ObjectId, Response = 1 }, default));
            Assert.Null(await bench.World.TryTradeAddItemAsync(
                seller.Session, new TradeAddItemRequestMsg { InventoryObjectId = piece.ObjectId, Count = 1 }, default));
            Assert.Null(await bench.World.TryTradeAddItemAsync(
                buyer.Session, new TradeAddItemRequestMsg { InventoryObjectId = buyerAdena, Count = 100 }, default));
            Assert.Null(await bench.World.TryTradeDoneAsync(seller.Session, new TradeDoneRequestMsg { Response = 1 }, default));
            Assert.Null(await bench.World.TryTradeDoneAsync(buyer.Session, new TradeDoneRequestMsg { Response = 1 }, default));

            Assert.Equal(sellerRows, CharacterInventory.Rows(seller.Inventory));
            Assert.Equal(buyerRows, CharacterInventory.Rows(buyer.Inventory));
            bench.World.StepSimulation();
            Assert.Equal(sellerSaved, seller.Saved());
            Assert.Equal(buyerSaved, buyer.Saved());
            Assert.DoesNotContain(bench.Ledger.Entries, entry => entry.Transaction.Kind == LedgerTxKind.TradeSettle);
        }
        finally
        {
            bench.World.StopCharacterSnapshots();
        }
    }

    static async Task<(NetTestKit Kit, ZoneSession Seller, ZoneEntity SellerEntity)> OpenAsync(
        NetTestKit kit, ZoneSession seller, ZoneSession buyer, ZoneEntity sellerEntity)
    {
        Assert.Null(await kit.World.TryTradeRequestAsync(
            seller, new TradeRequestMsg { TargetObjectId = buyer.ObjectId }, default));
        Assert.Null(await kit.World.TryTradeAnswerAsync(
            buyer, new TradeAnswerRequestMsg { RequestorObjectId = sellerEntity.ObjectId, Response = 1 }, default));
        return (kit, seller, sellerEntity);
    }

    /// <summary>Refuses durable journal writes for trade settlement so <see cref="LedgerMove.Commit"/> rolls bags back.</summary>
    sealed class RejectTradeSettleJournal : MemoryLedgerJournal
    {
        public override void Append(LedgerEntry entry)
        {
            if (entry.Transaction.Kind == LedgerTxKind.TradeSettle)
                throw new LedgerReconciliationException("test journal rejected TradeSettle");
            base.Append(entry);
        }
    }

}