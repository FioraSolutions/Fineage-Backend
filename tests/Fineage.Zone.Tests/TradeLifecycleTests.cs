using Fineage.Game;
using Fineage.Protocol;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Interlude trade lifecycle (Mobius <c>TradeList</c> / <c>Player.onActionRequest</c>): a request that is refused
/// never opens the plate, a pair that drifts out of <see cref="TradeProtocol.Distance"/> loses the session without
/// moving items, and the same happens when one of them drops. The client only draws the exchange, so every one of
/// these outcomes has to come back from the zone.
/// </summary>
[Trait("Category", "Integration")]
public sealed class TradeLifecycleTests
{
    static bool Offerable(ItemInstance item) =>
        !item.IsEquipped && item.Template.CanDropTradeStore && item.Count >= 1;

    static async Task<(NetTestKit Kit, NetBridgeRecorder Rec)> WorldAsync()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        await Task.CompletedTask;
        return (kit, rec);
    }

    [Fact]
    public async Task A_refused_request_answers_zero_and_never_opens_the_plate()
    {
        var (kit, rec) = await WorldAsync();
        var (seller, _) = await kit.EnterAsync(classId: 0);
        var (buyer, buyerEntity) = await kit.EnterAsync(classId: 1);

        Assert.Null(await kit.World.TryTradeRequestAsync(
            seller, new TradeRequestMsg { TargetObjectId = buyerEntity.ObjectId }, default));
        var ask = Assert.IsType<TradeAskMsg>(Assert.Single(rec.Of(nameof(IWorldEventPublisher.FanoutTradeAsk)))[1]);
        Assert.Equal(seller.ObjectId, ask.RequestorObjectId);

        Assert.Null(await kit.World.TryTradeAnswerAsync(
            buyer, new TradeAnswerRequestMsg { RequestorObjectId = seller.ObjectId, Response = 0 }, default));

        var results = rec.Of(nameof(IWorldEventPublisher.FanoutTradeRequestResult));
        Assert.Equal(0, Assert.IsType<TradeRequestResultMsg>(Assert.Single(results)[1]).Response);
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutTradeStart)));

        // The declined pair is free again: the requestor can ask a second time.
        Assert.Null(await kit.World.TryTradeRequestAsync(
            seller, new TradeRequestMsg { TargetObjectId = buyerEntity.ObjectId }, default));
    }

    [Fact]
    public async Task The_same_pair_cannot_hold_two_requests_at_once()
    {
        var (kit, rec) = await WorldAsync();
        var (a, _) = await kit.EnterAsync(classId: 0);
        var (b, bEntity) = await kit.EnterAsync(classId: 1);

        Assert.Null(await kit.World.TryTradeRequestAsync(
            a, new TradeRequestMsg { TargetObjectId = bEntity.ObjectId }, default));
        Assert.Equal(TradeProtocol.Busy, await kit.World.TryTradeRequestAsync(
            a, new TradeRequestMsg { TargetObjectId = bEntity.ObjectId }, default));
        Assert.Single(rec.Of(nameof(IWorldEventPublisher.FanoutTradeAsk)));
    }

    [Fact]
    public async Task A_request_across_more_than_the_retail_range_is_refused()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (a, _) = await kit.EnterAsync(classId: 0);
        var (b, bEntity) = await kit.EnterAsync(classId: 1, x: NetTestKit.ElfX + TradeProtocol.Distance + 50);

        Assert.Equal(TradeProtocol.Range, await kit.World.TryTradeRequestAsync(
            a, new TradeRequestMsg { TargetObjectId = bEntity.ObjectId }, default));
    }

    [Fact]
    public async Task Walking_out_of_range_closes_the_trade_without_moving_items()
    {
        var (kit, rec) = await WorldAsync();
        var (seller, sellerEntity) = await kit.EnterAsync(classId: 0);
        var (buyer, buyerEntity) = await kit.EnterAsync(classId: 1);
        var piece = sellerEntity.Inventory!.Items.First(Offerable);
        int buyerCount = buyerEntity.Inventory!.CountOf(piece.ItemId);

        Assert.Null(await kit.World.TryTradeRequestAsync(
            seller, new TradeRequestMsg { TargetObjectId = buyerEntity.ObjectId }, default));
        Assert.Null(await kit.World.TryTradeAnswerAsync(
            buyer, new TradeAnswerRequestMsg { RequestorObjectId = sellerEntity.ObjectId, Response = 1 }, default));
        Assert.Null(await kit.World.TryTradeAddItemAsync(
            seller, new TradeAddItemRequestMsg { InventoryObjectId = piece.ObjectId, Count = 1 }, default));

        // The zone ticks trade-range on every simulation step, so a walk-away ends the session by itself.
        buyerEntity.X = sellerEntity.X + TradeProtocol.Distance + 1;
        kit.World.TickTradeRangeForTests();

        var finished = rec.Of(nameof(IWorldEventPublisher.FanoutTradeFinished));
        Assert.Equal(2, finished.Count);
        Assert.All(finished, call => Assert.Equal(0, Assert.IsType<TradeFinishedMsg>(call[1]).Response));

        Assert.Equal(TradeProtocol.Session, await kit.World.TryTradeAddItemAsync(
            seller, new TradeAddItemRequestMsg { InventoryObjectId = piece.ObjectId, Count = 1 }, default));
        Assert.Contains(sellerEntity.Inventory.Items, i => i.ObjectId == piece.ObjectId);
        Assert.Equal(buyerCount, buyerEntity.Inventory.CountOf(piece.ItemId));
    }

    [Fact]
    public async Task Confirming_across_the_range_is_refused_instead_of_moving_items()
    {
        var (kit, rec) = await WorldAsync();
        var (seller, sellerEntity) = await kit.EnterAsync(classId: 0);
        var (buyer, buyerEntity) = await kit.EnterAsync(classId: 1);
        var piece = sellerEntity.Inventory!.Items.First(Offerable);
        int buyerCount = buyerEntity.Inventory!.CountOf(piece.ItemId);

        Assert.Null(await kit.World.TryTradeRequestAsync(
            seller, new TradeRequestMsg { TargetObjectId = buyerEntity.ObjectId }, default));
        Assert.Null(await kit.World.TryTradeAnswerAsync(
            buyer, new TradeAnswerRequestMsg { RequestorObjectId = sellerEntity.ObjectId, Response = 1 }, default));
        Assert.Null(await kit.World.TryTradeAddItemAsync(
            seller, new TradeAddItemRequestMsg { InventoryObjectId = piece.ObjectId, Count = 1 }, default));

        buyerEntity.X = sellerEntity.X + TradeProtocol.Distance + 1;
        Assert.Equal(TradeProtocol.Range, await kit.World.TryTradeDoneAsync(seller, new TradeDoneRequestMsg { Response = 1 }, default));

        var finished = rec.Of(nameof(IWorldEventPublisher.FanoutTradeFinished));
        Assert.Equal(2, finished.Count);
        Assert.All(finished, call => Assert.Equal(0, Assert.IsType<TradeFinishedMsg>(call[1]).Response));
        Assert.Contains(sellerEntity.Inventory.Items, i => i.ObjectId == piece.ObjectId);
        Assert.Equal(buyerCount, buyerEntity.Inventory.CountOf(piece.ItemId));

        // The session is gone, so a follow-up confirm is a plain session miss rather than a second cancel.
        Assert.Equal(TradeProtocol.Session, await kit.World.TryTradeDoneAsync(
            buyer, new TradeDoneRequestMsg { Response = 1 }, default));
    }

    [Fact]
    public async Task Logging_out_closes_the_trade_on_both_sides()
    {
        var (kit, rec) = await WorldAsync();
        var (seller, sellerEntity) = await kit.EnterAsync(classId: 0);
        var (buyer, buyerEntity) = await kit.EnterAsync(classId: 1);
        var piece = sellerEntity.Inventory!.Items.First(Offerable);

        Assert.Null(await kit.World.TryTradeRequestAsync(
            seller, new TradeRequestMsg { TargetObjectId = buyerEntity.ObjectId }, default));
        Assert.Null(await kit.World.TryTradeAnswerAsync(
            buyer, new TradeAnswerRequestMsg { RequestorObjectId = sellerEntity.ObjectId, Response = 1 }, default));
        Assert.Null(await kit.World.TryTradeAddItemAsync(
            seller, new TradeAddItemRequestMsg { InventoryObjectId = piece.ObjectId, Count = 1 }, default));

        await kit.World.LeaveAsync(seller, default);

        var finished = rec.Of(nameof(IWorldEventPublisher.FanoutTradeFinished));
        Assert.NotEmpty(finished);
        Assert.Contains(
            finished,
            call => Assert.IsAssignableFrom<IReadOnlyList<int>>(call[0]).Contains(buyerEntity.ObjectId));
        Assert.All(finished, call => Assert.Equal(0, Assert.IsType<TradeFinishedMsg>(call[1]).Response));

        // The survivor keeps a normal session: no plate, and the offered piece stayed in the other bag.
        Assert.Equal(TradeProtocol.Session, await kit.World.TryTradeAddItemAsync(
            buyer, new TradeAddItemRequestMsg { InventoryObjectId = piece.ObjectId, Count = 1 }, default));
    }

    [Fact]
    public async Task An_unanswered_request_expires_and_tells_the_requestor()
    {
        var (kit, rec) = await WorldAsync();
        var (seller, _) = await kit.EnterAsync(classId: 0);
        var (buyer, buyerEntity) = await kit.EnterAsync(classId: 1);

        Assert.Null(await kit.World.TryTradeRequestAsync(
            seller, new TradeRequestMsg { TargetObjectId = buyerEntity.ObjectId }, default));

        // Mobius REQUEST_TIMEOUT = 15 s: the partner never answers, so the ask is dropped and the requestor is told.
        kit.AdvanceToTickCovering(kit.Now.ToUnixTimeMilliseconds() + RequestProtocol.TimeoutMs);
        kit.World.RunStepForTest();

        var line = Assert.IsType<SystemMessageMsg>(
            rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage)).Last()[1]);
        Assert.Equal(ZoneWorld.SysMsgTradeRequestExpired, line.Id);
        Assert.Equal(buyerEntity.Name, Assert.Single(line.Params));

        // The ask is gone, so a late "yes" answers nothing and both sides are free again.
        Assert.Equal(TradeProtocol.Invite, await kit.World.TryTradeAnswerAsync(
            buyer, new TradeAnswerRequestMsg { RequestorObjectId = seller.ObjectId, Response = 1 }, default));
        Assert.Null(await kit.World.TryTradeRequestAsync(
            seller, new TradeRequestMsg { TargetObjectId = buyerEntity.ObjectId }, default));
    }

    [Fact]
    public async Task A_late_acceptance_after_the_deadline_opens_no_plate()
    {
        var (kit, rec) = await WorldAsync();
        var (seller, _) = await kit.EnterAsync(classId: 0);
        var (buyer, buyerEntity) = await kit.EnterAsync(classId: 1);

        Assert.Null(await kit.World.TryTradeRequestAsync(
            seller, new TradeRequestMsg { TargetObjectId = buyerEntity.ObjectId }, default));

        // The answer arrives after REQUEST_TIMEOUT but before the expiry tick ran: Mobius refuses it anyway.
        kit.AdvanceToTickCovering(kit.Now.ToUnixTimeMilliseconds() + RequestProtocol.TimeoutMs);
        Assert.Null(await kit.World.TryTradeAnswerAsync(
            buyer, new TradeAnswerRequestMsg { RequestorObjectId = seller.ObjectId, Response = 1 }, default));

        var results = rec.Of(nameof(IWorldEventPublisher.FanoutTradeRequestResult));
        Assert.Equal(0, Assert.IsType<TradeRequestResultMsg>(results[^1][1]).Response);
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutTradeStart)));
    }

    [Fact]
    public async Task Every_offer_clears_both_confirmations()
    {
        var (kit, rec) = await WorldAsync();
        var (seller, sellerEntity) = await kit.EnterAsync(classId: 0);
        var (buyer, buyerEntity) = await kit.EnterAsync(classId: 1);
        var piece = sellerEntity.Inventory!.Items.First(Offerable);

        Assert.Null(await kit.World.TryTradeRequestAsync(
            seller, new TradeRequestMsg { TargetObjectId = buyerEntity.ObjectId }, default));
        Assert.Null(await kit.World.TryTradeAnswerAsync(
            buyer, new TradeAnswerRequestMsg { RequestorObjectId = sellerEntity.ObjectId, Response = 1 }, default));
        Assert.Null(await kit.World.TryTradeDoneAsync(
            seller, new TradeDoneRequestMsg { Response = 1 }, default));

        var before = rec.Of(nameof(IWorldEventPublisher.FanoutTradeConfirmState)).Count;
        Assert.Null(await kit.World.TryTradeAddItemAsync(
            seller, new TradeAddItemRequestMsg { InventoryObjectId = piece.ObjectId, Count = 1 }, default));

        var confirms = rec.Of(nameof(IWorldEventPublisher.FanoutTradeConfirmState));
        Assert.True(confirms.Count > before, "the zone re-publishes the confirm state after an offer change");
        var last = Assert.IsType<TradeConfirmStateMsg>(confirms[^1][1]);
        Assert.Equal(0, last.SelfConfirmed);
        Assert.Equal(0, last.PartnerConfirmed);
    }
}
