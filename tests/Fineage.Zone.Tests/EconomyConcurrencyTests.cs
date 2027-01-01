using System.Diagnostics;
using Fineage.Accounts;
using Fineage.Login;
using Fineage.Testing;
using Fineage.Game.Economy;
using Fineage.Game.Services;
using Fineage.Protocol;
using Fineage.Zone.World;
using Xunit;
using Fineage.Game.Shops;
using Rig = Fineage.Zone.Tests.EconomyReconcileTests.Rig;
using static Fineage.Zone.Tests.NetShopTests;
using static Fineage.Zone.Tests.StoredStateAuditTests;

namespace Fineage.Zone.Tests;

/// <summary>
/// #955: two or more clients racing for the same goods, each from its own thread, through the command ingress of a
/// running simulation loop with the persist worker committing behind it. Racing commands land in the same step or in
/// consecutive ones; these prove the loser is refused on the state the winner left (no dupe, no loss) and that the
/// ledger, the store and the live world reconcile after the race, after the real shutdown path and after a restart.
/// </summary>
public sealed class EconomyConcurrencyTests
{
    const int KeeperObjectId = 61001;
    const int Adena = 57;
    const int Scroll = 736;
    const int Harvester = 5125;

    /// <summary>Starts every call on its own thread at once.</summary>
    static async Task<string?[]> Race(params Func<Task<string?>>[] calls)
    {
        var go = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int ready = 0;
        var running = calls.Select(call => Task.Run(async () =>
        {
            Interlocked.Increment(ref ready);
            await go.Task;
            return await call();
        })).ToArray();
        SpinWait.SpinUntil(() => Volatile.Read(ref ready) == calls.Length, TimeSpan.FromSeconds(5));
        go.SetResult();
        return await Task.WhenAll(running).WaitAsync(TimeSpan.FromSeconds(60));
    }

    static WorldBench Boot(Rig rig) => rig.Boot();

    /// <summary>
    /// The production shape: the simulation loop and the persist worker run, handlers submit commands from their own
    /// threads. Disposing stops the loop through its real shutdown path (save online players, stop the worker, flush
    /// the journal) and then reconciles.
    /// </summary>
    sealed class Live : IAsyncDisposable
    {
        readonly WorldBench _bench;
        readonly CancellationTokenSource _stop = new();

        public Live(WorldBench bench)
        {
            _bench = bench;
            bench.World.StartSimulation(_stop.Token);
        }

        public Task<string?> Run(BenchPlayer player, ZoneCommand command) =>
            _bench.World.ExecuteAsync(player.Session, command, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));

        public async Task StopSimulationAsync()
        {
            if (!_stop.IsCancellationRequested)
            {
                _stop.Cancel();
                await _bench.World.WaitSimulationAsync().WaitAsync(TimeSpan.FromSeconds(60));
            }
        }

        public async ValueTask DisposeAsync()
        {
            await StopSimulationAsync();
            if (!_bench.World.FlushEconomyForReconcile(TimeSpan.FromSeconds(60)))
            {
                throw new Xunit.Sdk.XunitException(
                    "economy flush after shutdown failed: " + _bench.World.DescribeEconomyDirty());
            }
            var report = _bench.World.ReconcileEconomy("after-shutdown");
            report.ThrowIfViolations();
        }
    }

    static LedgerHoldings Ledger(WorldBench bench, LedgerAccount account) => bench.World.Ledger.HoldingsOf(account);

    static Func<Task<string?>>[] Each<T>(IEnumerable<T> items, Func<T, Task<string?>> call) =>
        items.Select(item => (Func<Task<string?>>)(() => call(item))).ToArray();

    static Func<Task<string?>>[] Times(int n, Func<Task<string?>> call) => Enumerable.Repeat(call, n).ToArray();

    static int[] GroundStacks(WorldBench bench) => bench.World.Ledger.NonEmptyAccounts()
        .Where(x => x.Account.Container == LedgerContainer.Ground).Select(x => x.Account.OwnerId).ToArray();

    /// <summary>A reconnect through the running loop (the bench's enter reads the entity off the turn).</summary>
    static async Task<BenchPlayer> ReenterAsync(WorldBench bench, BenchPlayer left)
    {
        ZoneSession session = ZoneHandoffTestKit.NewRelogSession(left, bench.Now());
        Assert.True(await bench.World.TryEnterAsync(session, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)));
        ZoneEntity? player = null;
        bench.World.RunOnWorldThread(() => Assert.True(bench.World.TryGetLivePlayer(session, out player)));
        HandoffTicket ticket = playTicket(bench, left);
        return new BenchPlayer(bench.World, left.Store, session, player!, ticket);
    }

    static HandoffTicket playTicket(WorldBench bench, BenchPlayer left)
    {
        var login = new LoginService(
            left.Store,
            new ZoneTicketStore(left.Store, bench.World.SessionOwner),
            WorldStatePunishments.Gate(left.Store),
            LoginServiceDependencies.Create(bench.Now));
        var play = login.Select(left.Ticket.Account, left.ObjectId);
        Assert.True(play.Ok && play.Value != null, play.Message);
        return play.Value!;
    }

    [Fact]
    public async Task Pickup_races_have_one_winner_per_stack()
    {
        var bench = Boot(new Rig());
        var a = await bench.EnterAsync("pka", "PkA",
            items: [new StoredItem(Adena, 500, -1), new StoredItem(Harvester, 1, -1)], x: 0, y: 0, z: 0);
        var pickers = new List<BenchPlayer>();
        for (int i = 0; i < 4; i++)
            pickers.Add(await bench.EnterAsync($"pk{i}", $"Pk{i}", items: [new StoredItem(Adena, 1, -1)], x: 10 + i, y: 0, z: 0));
        int piece = a.Slot(Harvester);
        int adena = a.Slot(Adena);
        var winners = new List<int>();

        await using (var live = new Live(bench))
        {
            for (int round = 0; round < 8; round++)
            {
                bool dropPiece = round % 2 == 0;
                Assert.Null(dropPiece
                    ? await live.Run(round == 0 ? a : pickers[winners[^1]], new DropItemCommand(piece, 1, 10, 0, 0))
                    : await live.Run(a, new DropItemCommand(adena, 20, 10, 0, 0)));
                int ground = dropPiece ? piece : GroundStacks(bench).Single(id => id != piece);
                var results = await Race(Each(pickers, p => live.Run(p, new PickupCommand(ground))));
                Assert.Single(results, result => result == null);
                if (dropPiece)
                    winners.Add(Array.FindIndex(results, result => result == null));
                Assert.Empty(GroundStacks(bench));
            }
        }

        Assert.Single(pickers, p => p.Inventory.Find(piece) != null);
        Assert.Equal(4 + 4 * 20, pickers.Sum(p => p.Inventory.CountOf(Adena)));
        Assert.Equal(500 - 4 * 20, a.Inventory.CountOf(Adena));
    }


    /// <summary>Shows the private warehouse page so its links pass validateHtmlAction.</summary>
    static async Task ShowWarehouseAsync(Live live, BenchPlayer actor)
    {
        Assert.Null(await live.Run(actor, new NpcTalkCommand(KeeperObjectId)));
        Assert.Null(await live.Run(actor, new BypassCommand(0, $"npc_{KeeperObjectId}_Chat 1")));
    }

    [Fact]
    public async Task Warehouse_deposit_and_withdraw_races_move_each_unit_once()
    {
        var bench = Boot(new Rig());
        var a = await bench.EnterAsync("wha", "WhA",
            items: [new StoredItem(Adena, 5000, -1), new StoredItem(Scroll, 10, -1)], x: 0, y: 0, z: 0);
        var store = LedgerAccount.Warehouse(a.ObjectId);
        long adena = a.Inventory.CountOf(Adena);
        int scrolls = a.Slot(Scroll);
        int deposited, withdrawn;

        await using (var live = new Live(bench))
        {
            await ShowWarehouseAsync(live, a);
            Assert.Null(await live.Run(a, new BypassCommand(0, $"npc_{KeeperObjectId}_DepositP")));
            var deposits = await Race(Times(8, () => live.Run(a, new WarehouseDepositCommand(KeeperObjectId, [new WarehouseLine(scrolls, 3)]))));
            deposited = deposits.Count(result => result == null);

            await ShowWarehouseAsync(live, a);
            Assert.Null(await live.Run(a, new BypassCommand(0, $"npc_{KeeperObjectId}_WithdrawP")));
            int stored = a.Player.Warehouse!.Items.Single(stack => stack.ItemId == Scroll).ObjectId;
            var withdrawals = await Race(Times(6, () => live.Run(a, new WarehouseWithdrawCommand(KeeperObjectId, [new WarehouseLine(stored, 4)]))));
            withdrawn = withdrawals.Count(result => result == null);
        }

        // Mobius answers an over-count deposit or withdrawal with a system message, not an error: count what moved.
        var ledger = bench.World.Ledger;
        long fees = ledger.HoldingsOf(LedgerAccount.Of(SystemAccount.Fees)).CountOf(Adena);
        long kept = ledger.HoldingsOf(store).CountOf(Scroll);
        Assert.Equal(10, a.Inventory.CountOf(Scroll) + kept);
        Assert.Equal(adena, a.Inventory.CountOf(Adena) + fees);
        Assert.Equal(a.Player.Warehouse!.Items.Where(stack => stack.ItemId == Scroll).Sum(stack => stack.Count), kept);
        Assert.True(fees % WarehouseRules.DepositFee(1) == 0 && fees / WarehouseRules.DepositFee(1) <= 3,
            $"{fees} adena of fees for at most three 3-scroll deposits of a 10-scroll stack ({deposited} answered ok)");
        Assert.True(kept >= 1 && kept <= 9, $"warehouse keeps {kept} scrolls after the withdraw race ({withdrawn} answered ok)");
    }

    [Fact]
    public async Task A_piece_offered_in_a_trade_and_dropped_at_once_ends_in_exactly_one_place()
    {
        var bench = Boot(new Rig());
        var a = await bench.EnterAsync("tda", "TdA", items: [new StoredItem(Adena, 100, -1)], x: 0, y: 0, z: 0);
        var b = await bench.EnterAsync("tdb", "TdB", items: [new StoredItem(Adena, 100, -1)], x: 20, y: 0, z: 0);
        var outcomes = new List<string>();

        await using (var live = new Live(bench))
        {
            for (int round = 0; round < 12; round++)
            {
                Assert.Null(await bench.World.TryGiveItemAsync(a.Session, Harvester, 1, CancellationToken.None));
                int piece = a.Inventory.Items.Single(item => item.ItemId == Harvester).ObjectId;
                Assert.Null(await live.Run(a, new TradeRequestCommand(new TradeRequestMsg { TargetObjectId = b.ObjectId })));
                Assert.Null(await live.Run(b, new TradeAnswerCommand(
                    new TradeAnswerRequestMsg { RequestorObjectId = a.ObjectId, Response = 1 })));
                Assert.Null(await live.Run(a, new TradeAddItemCommand(
                    new TradeAddItemRequestMsg { InventoryObjectId = piece, Count = 1 })));

                Func<Task<string?>> drop = () => live.Run(a, new DropItemCommand(piece, 1, 10, 0, 0));
                Func<Task<string?>> settle = async () =>
                    await live.Run(a, new TradeDoneCommand(new TradeDoneRequestMsg { Response = 1 }))
                    ?? await live.Run(b, new TradeDoneCommand(new TradeDoneRequestMsg { Response = 1 }));
                var results = round % 2 == 0 ? await Race(drop, settle) : await Race(settle, drop);

                // Whatever is left of the trade is cancelled before the next round.
                await live.Run(a, new TradeDoneCommand(new TradeDoneRequestMsg { Response = 0 }));
                var report = bench.World.ReconcileEconomyFlushed($"trade-drop-{round}");
                report.ThrowIfViolations();
                bool onGround = GroundStacks(bench).Contains(piece);
                var owner = bench.World.Ledger.OwnerOf(piece);
                Assert.True(owner == (onGround ? LedgerAccount.Ground(piece) : LedgerAccount.Inventory(b.ObjectId)),
                    $"round {round}: piece {piece} owned by {owner}, on ground={onGround} ({results[0]}, {results[1]})");
                outcomes.Add(onGround ? "drop" : "trade");
                if (onGround)
                    Assert.Null(await live.Run(b, new PickupCommand(piece)));
            }
        }

        Assert.Equal(12, b.Inventory.Items.Count(item => item.ItemId == Harvester));
        Assert.DoesNotContain(a.Inventory.Items, item => item.ItemId == Harvester);
    }

    [Fact]
    public async Task Limited_shop_buyers_race_for_the_last_stock_without_oversell()
    {
        var clock = new MutableClock();
        WorldBench bench = Limited(clock);
        var buyerA = await bench.EnterAsync("shsa", "ShA", items: [new StoredItem(Adena, 1000, -1)]);
        var buyerB = await bench.EnterAsync("shsb", "ShB", items: [new StoredItem(Adena, 1000, -1)]);

        await using (var live = new Live(bench))
        {
            foreach (var buyer in new[] { buyerA, buyerB })
            {
                Assert.Null(await live.Run(buyer, new NpcTalkCommand(MerchantObjectId)));
                Assert.Null(await live.Run(buyer, new BypassCommand(0, $"npc_{MerchantObjectId}_Buy 7")));
            }

            await Race(
                () => live.Run(buyerA, new BuyCommand(MerchantObjectId, 7, [new ShopLine(Stone, 1)])),
                () => live.Run(buyerB, new BuyCommand(MerchantObjectId, 7, [new ShopLine(Stone, 1)])));

            Assert.Single(bench.Ledger.Entries, e => e.Transaction.Kind == LedgerTxKind.ShopBuy);
            Assert.Equal(1, buyerA.Inventory.CountOf(Stone) + buyerB.Inventory.CountOf(Stone));
            Assert.Null(await live.Run(buyerA, new BypassCommand(0, $"npc_{MerchantObjectId}_Buy 7")));
            Assert.Equal(0, LastBuyList(bench.Rec).Items.Single(item => item.ItemId == Stone).Count);
        }
    }

    [Fact]
    public async Task Buyers_racing_for_one_private_store_listing_pay_once()
    {
        var rig = new Rig();
        var bench = Boot(rig);
        var seller = await bench.EnterAsync("pss", "PsS",
            items: [new StoredItem(Adena, 10, -1), new StoredItem(Harvester, 1, -1), new StoredItem(Scroll, 5, -1)],
            x: 0, y: 0, z: 0);
        var buyers = new List<BenchPlayer>();
        for (int i = 0; i < 3; i++)
            buyers.Add(await bench.EnterAsync($"psb{i}", $"PsB{i}", items: [new StoredItem(Adena, 1000, -1)], x: 15 + i, y: 0, z: 0));
        int piece = seller.Slot(Harvester);
        int scrolls = seller.Slot(Scroll);
        int pieceSales, scrollSales;
        string?[] pieceRace, scrollRace;

        await using (var live = new Live(bench))
        {
            Assert.Null(await live.Run(seller, new SetPrivateStoreSellCommand(new SetPrivateStoreSellMsg
            {
                Message = "race",
                Items =
                [
                    new PrivateStoreSellRowMsg { InventoryObjectId = piece, Count = 1, Price = 300 },
                    new PrivateStoreSellRowMsg { InventoryObjectId = scrolls, Count = 5, Price = 10 }
                ]
            })));
            foreach (var buyer in buyers)
                Assert.Null(await live.Run(buyer, new PrivateStoreListCommand(
                    new PrivateStoreListRequestMsg { StoreObjectId = seller.ObjectId })));

            pieceRace = await Race(Each(buyers, buyer => live.Run(buyer, new PrivateStoreBuyCommand(new PrivateStoreBuyMsg
            {
                StoreObjectId = seller.ObjectId,
                Items = [new PrivateStoreSellRowMsg { InventoryObjectId = piece, Count = 1, Price = 300 }]
            }))));
            pieceSales = pieceRace.Count(result => result == null);
            scrollRace = await Race(Each(buyers, buyer => live.Run(buyer, new PrivateStoreBuyCommand(new PrivateStoreBuyMsg
            {
                StoreObjectId = seller.ObjectId,
                Items = [new PrivateStoreSellRowMsg { InventoryObjectId = scrolls, Count = 2, Price = 10 }]
            }))));
            scrollSales = scrollRace.Count(result => result == null);
        }

        string Codes() => $"piece=[{string.Join(",", pieceRace)}] scrolls=[{string.Join(",", scrollRace)}]";
        Assert.True(pieceSales == 1, Codes());
        Assert.True(scrollSales == 2, Codes());
        Assert.Single(buyers, buyer => buyer.Inventory.Find(piece) != null);
        Assert.Equal(1, seller.Inventory.CountOf(Scroll));
        Assert.Equal(4, buyers.Sum(buyer => buyer.Inventory.CountOf(Scroll)));
        Assert.Equal(10 + 300 + 2 * 2 * 10, seller.Inventory.CountOf(Adena));
        Assert.Equal(3000 - 300 - 2 * 2 * 10, buyers.Sum(buyer => buyer.Inventory.CountOf(Adena)));
        Assert.Single(rig.Durable, entry =>
            entry.Transaction.Kind == LedgerTxKind.StoreSale && entry.Transaction.Postings.Any(p => p.InstanceIds.Contains(piece)));
    }

    [Fact]
    public async Task Seller_quitting_store_mid_purchase_races_with_buyer()
    {
        var rig = new Rig();
        var bench = Boot(rig);
        var seller = await bench.EnterAsync("psq", "PsQ",
            items: [new StoredItem(Adena, 10, -1), new StoredItem(Harvester, 1, -1)], x: 0, y: 0, z: 0);
        var buyer = await bench.EnterAsync("psq2", "PsQ2", items: [new StoredItem(Adena, 500, -1)], x: 15, y: 0, z: 0);
        int piece = seller.Slot(Harvester);

        await using (var live = new Live(bench))
        {
            Assert.Null(await live.Run(seller, new SetPrivateStoreSellCommand(new SetPrivateStoreSellMsg
            {
                Items = [new PrivateStoreSellRowMsg { InventoryObjectId = piece, Count = 1, Price = 120 }]
            })));

            var results = await Race(
                () => live.Run(seller, new PrivateStoreQuitCommand()),
                () => live.Run(buyer, new PrivateStoreBuyCommand(new PrivateStoreBuyMsg
                {
                    StoreObjectId = seller.ObjectId,
                    Items = [new PrivateStoreSellRowMsg { InventoryObjectId = piece, Count = 1, Price = 120 }]
                })));

            bool sold = buyer.Inventory.Find(piece) != null;
            // Quit always answers ok when the seller is in world; closing an already-sold store is valid. The race is
            // which command the simulation applies first: quit-first refuses buy with store_closed; buy-first completes
            // the sale and quit still succeeds.
            Assert.Equal(results[1] == null, sold);
            if (!sold)
                Assert.Equal(PrivateStoreProtocol.Closed, results[1]);
            Assert.Null(results[0]);
            Assert.Equal(1, seller.Inventory.CountOf(Harvester) + buyer.Inventory.CountOf(Harvester));
        }
    }

    /// <summary>#1477 Case A: warehouse commit gated, then logout; reconcile only after detach.</summary>
    [Fact]
    public async Task Case_A_reconcile_flush_while_blocked_step_commit_then_logout_cleans_up()
    {
        var sw = Stopwatch.StartNew();
        var rig = new Rig();
        var bench = Boot(rig);
        var other = await bench.EnterAsync("cao", "CaO", items: [new StoredItem(Adena, 10, -1)], x: 20, y: 0, z: 0);
        var a = await bench.EnterAsync("caa", "CaA",
            items: [new StoredItem(Adena, 5000, -1), new StoredItem(Scroll, 40, -1)], x: 0, y: 0, z: 0);
        int victimId = a.ObjectId;
        const long expectedScrolls = 40;

        await ShowWarehouseSteppedAsync(bench, a);
        Assert.Null(await RunSteppedAsync(bench, a, new BypassCommand(0, $"npc_{KeeperObjectId}_DepositP")));
        int scrolls = a.Slot(Scroll);
        int adena = a.Slot(Adena);

        var gate = new ManualResetEventSlim(false);
        Task<string?>? deposit = null;
        Task<string?>? drop = null;
        Task<string?>? grant = null;
        Task? leave = null;
        Task<EconomyReconcileReport>? racing = null;
        try
        {
            rig.Store.ResetEnteredSignal();
            rig.Store.Gate = gate;
            rig.Store.GateWhen = null;

            deposit = bench.World.ExecuteAsync(
                a.Session, new WarehouseDepositCommand(KeeperObjectId, [new WarehouseLine(scrolls, 1)]), CancellationToken.None);
            Assert.True(
                SpinWait.SpinUntil(() =>
                {
                    if (!rig.Store.Entered.IsSet)
                        bench.World.StepSimulationWithoutEconomyWait();
                    return rig.Store.Entered.IsSet;
                }, TimeSpan.FromSeconds(15)),
                "economy commit never reached the store gate");
            AssertWarehouseStepCommit(rig.Store, victimId);
            Assert.True(a.Session.InWorld, "player should still be in world before logout");

            drop = bench.World.ExecuteAsync(a.Session, new DropItemCommand(adena, 7, 10, 0, 0), CancellationToken.None);
            grant = bench.World.TryGiveItemAsync(a.Session, Adena, 11, CancellationToken.None);
            leave = bench.World.LeaveAsync(a.Session, CancellationToken.None);
            await PumpUntilDetachedAsync(bench, a.Session, TimeSpan.FromSeconds(30));
            Assert.False(a.Session.InWorld, "player did not detach before reconcile");

            var blocked = await ReconcileBlockedOneSecondAsync(bench);
            AssertCaseABlockedReconcile(blocked, victimId);

            int offlineBeforeRacing = bench.World.DescribeEconomyDirty().DirtyOfflineBags;
            racing = StartRacingReconcileAsync(bench);
            await Task.Delay(250).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(racing.IsCompleted, "racing reconcile finished before the store gate opened");
            Assert.False(gate.IsSet, "gate must still be closed while racing reconcile waits");
            Assert.Equal(offlineBeforeRacing, bench.World.DescribeEconomyDirty().DirtyOfflineBags);
        }
        finally
        {
            await ReleaseGateAndDrainAsync(
                bench, rig, gate,
                racing,
                deposit != null && drop != null && grant != null && leave != null
                    ? [deposit, drop, grant, leave]
                    : null,
                TimeSpan.FromSeconds(120));
            gate.Dispose();
        }

        var depositResult = await deposit!;
        if (depositResult != null)
            Assert.Contains("economy_commit_failed", depositResult);
        var dropResult = await drop!;
        if (dropResult != null)
            Assert.Equal("world", dropResult);
        var grantResult = await grant!;
        if (grantResult != null)
            Assert.Equal("world", grantResult);
        await leave!;
        long expectedAdenaTotal = ExpectedCaseAAdenaTotal(grantResult);
        Assert.True(
            SpinWait.SpinUntil(() => bench.World.EconomyPersistPending == 0, TimeSpan.FromSeconds(30)),
            "economy batches still pending: " + bench.World.DescribeEconomyDirty());
        foreach (int ground in GroundStacks(bench))
            Assert.Null(await RunSteppedAsync(bench, other, new PickupCommand(ground)));

        AssertScrollConservation(bench, rig, victimId, other.ObjectId, expectedScrolls);
        AssertAdenaConservation(bench, rig, victimId, other.ObjectId, expectedAdenaTotal);
        bench.World.ReconcileEconomyFlushed("case-a-after-release").ThrowIfViolations();
        a = await ReenterAsync(bench, a);
        AssertScrollConservation(bench, rig, victimId, other.ObjectId, expectedScrolls);
        AssertAdenaConservation(bench, rig, victimId, other.ObjectId, expectedAdenaTotal);
        sw.Stop();
        Xunit.Assert.True(sw.Elapsed < TimeSpan.FromMinutes(3), $"Case A wall time {sw.Elapsed}");
    }

    /// <summary>#1477 Case B: sibling economy commits land, then logout commit alone is gated.</summary>
    [Fact]
    public async Task Case_B_reconcile_flush_while_logout_commit_blocked_after_sibling_economy_landed()
    {
        var sw = Stopwatch.StartNew();
        var rig = new Rig();
        var bench = Boot(rig);
        var other = await bench.EnterAsync("cbo", "CbO", items: [new StoredItem(Adena, 10, -1)], x: 20, y: 0, z: 0);
        var a = await bench.EnterAsync("cba", "CbA",
            items: [new StoredItem(Adena, 5000, -1), new StoredItem(Scroll, 40, -1)], x: 0, y: 0, z: 0);
        int victimId = a.ObjectId;
        const long expectedScrolls = 40;
        const long expectedAdenaTotal = 5000 + 10 + 11 - 10 + 10 - 30;

        await ShowWarehouseSteppedAsync(bench, a);
        Assert.Null(await RunSteppedAsync(bench, a, new BypassCommand(0, $"npc_{KeeperObjectId}_DepositP")));
        int scrolls = a.Slot(Scroll);
        int adena = a.Slot(Adena);

        Assert.Null(await RunSteppedAsync(bench, a,
            new WarehouseDepositCommand(KeeperObjectId, [new WarehouseLine(scrolls, 1)])));
        Assert.Null(await RunSteppedAsync(bench, a, new DropItemCommand(adena, 7, 10, 0, 0)));
        Assert.Null(await GiveSteppedAsync(bench, a, Adena, 11));
        Assert.True(
            SpinWait.SpinUntil(() => bench.World.EconomyPersistPending == 0, TimeSpan.FromSeconds(30)),
            "sibling economy never quiesced before logout gate");

        var gate = new ManualResetEventSlim(false);
        Task? leave = null;
        Task<EconomyReconcileReport>? racing = null;
        try
        {
            rig.Store.ResetEnteredSignal();
            rig.Store.Gate = gate;
            rig.Store.GateWhen = bags => bags.Any(b => b.CharacterId == victimId);

            leave = bench.World.LeaveAsync(a.Session, CancellationToken.None);
            Assert.True(
                SpinWait.SpinUntil(() =>
                {
                    if (!rig.Store.Entered.IsSet)
                        bench.World.StepSimulationWithoutEconomyWait();
                    return rig.Store.Entered.IsSet;
                }, TimeSpan.FromSeconds(15)),
                "logout economy commit never reached the store gate");
            AssertLogoutCommit(rig.Store, victimId);

            await PumpUntilDetachedAsync(bench, a.Session, TimeSpan.FromSeconds(30));
            Assert.False(a.Session.InWorld, "player did not detach before reconcile");

            var blocked = await ReconcileBlockedOneSecondAsync(bench);
            AssertOnlyNotQuiescent(blocked);

            racing = StartRacingReconcileAsync(bench);
            await Task.Delay(250).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(racing.IsCompleted, "racing reconcile finished before the store gate opened");
        }
        finally
        {
            await ReleaseGateAndDrainAsync(bench, rig, gate, racing, leave != null ? [leave] : null, TimeSpan.FromSeconds(120));
            gate.Dispose();
        }

        Assert.True(
            SpinWait.SpinUntil(() => bench.World.EconomyPersistPending == 0, TimeSpan.FromSeconds(30)),
            "economy batches still pending: " + bench.World.DescribeEconomyDirty());
        foreach (int ground in GroundStacks(bench))
            Assert.Null(await RunSteppedAsync(bench, other, new PickupCommand(ground)));

        AssertScrollConservation(bench, rig, victimId, other.ObjectId, expectedScrolls);
        AssertAdenaConservation(bench, rig, victimId, other.ObjectId, expectedAdenaTotal);
        bench.World.ReconcileEconomyFlushed("case-b-after-release").ThrowIfViolations();
        a = await ReenterAsync(bench, a);
        AssertScrollConservation(bench, rig, victimId, other.ObjectId, expectedScrolls);
        AssertAdenaConservation(bench, rig, victimId, other.ObjectId, expectedAdenaTotal);
        sw.Stop();
        Xunit.Assert.True(sw.Elapsed < TimeSpan.FromMinutes(3), $"Case B wall time {sw.Elapsed}");
    }

    static async Task<string?> RunSteppedAsync(WorldBench bench, BenchPlayer player, ZoneCommand command)
    {
        var task = bench.World.ExecuteAsync(player.Session, command, CancellationToken.None);
        await PumpStepsUntilAsync(bench, task, TimeSpan.FromSeconds(30));
        return await task;
    }

    static async Task<string?> GiveSteppedAsync(WorldBench bench, BenchPlayer player, int itemId, int count)
    {
        var task = bench.World.TryGiveItemAsync(player.Session, itemId, count, CancellationToken.None);
        await PumpStepsUntilAsync(bench, task, TimeSpan.FromSeconds(30));
        return await task;
    }

    static async Task PumpStepsUntilAsync(WorldBench bench, Task task, TimeSpan budget)
    {
        using var timeout = new CancellationTokenSource(budget);
        while (!task.IsCompleted)
        {
            bench.World.StepSimulationWithoutEconomyWait();
            await Task.Delay(5, timeout.Token);
        }
    }

    static async Task WaitAllWithStepsAsync(WorldBench bench, Task[] tasks, TimeSpan budget)
    {
        using var timeout = new CancellationTokenSource(budget);
        while (tasks.Any(t => !t.IsCompleted))
        {
            bench.World.StepSimulationWithoutEconomyWait();
            await Task.Delay(10, timeout.Token);
        }

        await Task.WhenAll(tasks);
    }

    static async Task ReleaseGateAndDrainAsync(
        WorldBench bench,
        Rig rig,
        ManualResetEventSlim gate,
        Task<EconomyReconcileReport>? racing,
        Task[]? workers,
        TimeSpan workerBudget)
    {
        rig.Store.Gate = null;
        rig.Store.GateWhen = null;
        if (!gate.IsSet)
            gate.Set();
        if (racing != null)
            await WaitForReconcileTaskAsync(bench, racing, TimeSpan.FromSeconds(25));
        if (workers != null)
            await WaitAllWithStepsAsync(bench, workers, workerBudget);
    }

    static async Task WaitForReconcileTaskAsync(WorldBench bench, Task<EconomyReconcileReport> racing, TimeSpan budget)
    {
        using var timeout = new CancellationTokenSource(budget);
        while (!racing.IsCompleted)
        {
            bench.World.StepSimulationWithoutEconomyWait();
            await Task.Delay(1, timeout.Token);
        }

        (await racing).ThrowIfViolations();
    }

    static async Task ShowWarehouseSteppedAsync(WorldBench bench, BenchPlayer actor)
    {
        Assert.Null(await RunSteppedAsync(bench, actor, new NpcTalkCommand(KeeperObjectId)));
        Assert.Null(await RunSteppedAsync(bench, actor, new BypassCommand(0, $"npc_{KeeperObjectId}_Chat 1")));
    }

    static async Task PumpUntilDetachedAsync(WorldBench bench, ZoneSession session, TimeSpan budget)
    {
        using var timeout = new CancellationTokenSource(budget);
        while (session.InWorld)
        {
            bench.World.StepSimulationWithoutEconomyWait();
            await Task.Delay(25, timeout.Token);
        }
    }

    static void AssertOnlyNotQuiescent(EconomyReconcileReport report)
    {
        Assert.False(report.Ok, report.Summary + Environment.NewLine + string.Join(Environment.NewLine, report.Violations));
        Assert.Single(report.Violations);
        Assert.Equal(EconomyReconcileViolation.NotQuiescent, report.Violations[0].Code);
    }

    /// <summary>Warehouse fee plus optional grant when logout did not win before the grant landed.</summary>
    static long ExpectedCaseAAdenaTotal(string? grantResult) =>
        5000L + 10L - 30L + (grantResult == null ? 11L : 0L);

    static void AssertCaseABlockedReconcile(EconomyReconcileReport report, int victimCharacterId)
    {
        Assert.False(report.Ok, report.Summary + Environment.NewLine + string.Join(Environment.NewLine, report.Violations));
        Assert.Contains(report.Violations, v => v.Code == EconomyReconcileViolation.NotQuiescent);
        foreach (var violation in report.Violations)
        {
            if (violation.Code == EconomyReconcileViolation.NotQuiescent)
                continue;
            Assert.Equal(EconomyReconcileViolation.StoreDivergence, violation.Code);
            Assert.Equal(victimCharacterId, violation.OwnerId);
            Assert.True(
                violation.Container.Equals("warehouse", StringComparison.OrdinalIgnoreCase)
                || violation.Container.Equals("inventory", StringComparison.OrdinalIgnoreCase),
                violation.ToString());
            Assert.Contains(Scroll.ToString(), violation.Detail);
        }

        Assert.DoesNotContain(report.Violations, v => v.Code == EconomyReconcileViolation.PieceInTwoPlaces);
        Assert.DoesNotContain(report.Violations, v => v.Code == EconomyReconcileViolation.LiveDivergence);
        Assert.DoesNotContain(report.Violations, v => v.Code == EconomyReconcileViolation.LedgerInvariant);
    }

    static void AssertWarehouseStepCommit(DurableStore store, int characterId)
    {
        Assert.NotNull(store.LastEnteredBags);
        Assert.Contains(store.LastEnteredBags, bag => bag.CharacterId == characterId && bag.Warehouse is { Count: > 0 });
    }

    static void AssertLogoutCommit(DurableStore store, int characterId)
    {
        Assert.NotNull(store.LastEnteredBags);
        Assert.Contains(store.LastEnteredBags, bag => bag.CharacterId == characterId);
        Assert.True(
            store.LastEnteredBags!.Any(bag => bag.CharacterId == characterId && bag.Inventory is { Count: > 0 })
            || store.LastEnteredBags.Any(bag => bag.CharacterId == characterId && bag.Warehouse is { Count: > 0 }),
            "logout commit should carry the leaving character's inventory or warehouse snapshot");
    }

    static long ScrollOnGround(WorldBench bench)
    {
        long total = 0;
        foreach (var (account, holdings) in bench.World.Ledger.NonEmptyAccounts())
        {
            if (account.Container == LedgerContainer.Ground)
                total += holdings.CountOf(Scroll);
        }

        return total;
    }

    static long ScrollInStore(Rig rig, int characterId)
    {
        var row = rig.Store.Inner.FindByCharacterId(characterId)
            ?? throw new Xunit.Sdk.XunitException($"store row missing for character {characterId}");
        long total = 0;
        total += row.Items?.Where(r => r.ItemId == Scroll).Sum(r => (long)r.Count) ?? 0;
        total += row.Warehouse?.Where(r => r.ItemId == Scroll).Sum(r => (long)r.Count) ?? 0;
        total += row.Freight?.Where(r => r.ItemId == Scroll).Sum(r => (long)r.Count) ?? 0;
        return total;
    }

    static long ScrollLedgerTotal(WorldBench bench, int victimId, int otherId)
    {
        long total = 0;
        total += bench.World.Ledger.HoldingsOf(LedgerAccount.Inventory(victimId)).CountOf(Scroll);
        total += bench.World.Ledger.HoldingsOf(LedgerAccount.Warehouse(victimId)).CountOf(Scroll);
        total += bench.World.Ledger.HoldingsOf(LedgerAccount.Inventory(otherId)).CountOf(Scroll);
        total += ScrollOnGround(bench);
        return total;
    }

    static void AssertScrollConservation(WorldBench bench, Rig rig, int victimId, int otherId, long expected)
    {
        long ledger = ScrollLedgerTotal(bench, victimId, otherId);
        long store = ScrollInStore(rig, victimId) + ScrollInStore(rig, otherId);
        Assert.Equal(expected, ledger);
        Assert.Equal(expected, store);
    }

    static long AdenaOnGround(WorldBench bench)
    {
        long total = 0;
        foreach (var (account, holdings) in bench.World.Ledger.NonEmptyAccounts())
        {
            if (account.Container == LedgerContainer.Ground)
                total += holdings.CountOf(Adena);
        }

        return total;
    }

    static long AdenaInStore(Rig rig, int characterId)
    {
        var row = rig.Store.Inner.FindByCharacterId(characterId)
            ?? throw new Xunit.Sdk.XunitException($"store row missing for character {characterId}");
        long total = 0;
        total += row.Items?.Where(r => r.ItemId == Adena).Sum(r => (long)r.Count) ?? 0;
        total += row.Warehouse?.Where(r => r.ItemId == Adena).Sum(r => (long)r.Count) ?? 0;
        total += row.Freight?.Where(r => r.ItemId == Adena).Sum(r => (long)r.Count) ?? 0;
        return total;
    }

    static long AdenaLedgerTotal(WorldBench bench, int victimId, int otherId)
    {
        long total = 0;
        total += bench.World.Ledger.HoldingsOf(LedgerAccount.Inventory(victimId)).CountOf(Adena);
        total += bench.World.Ledger.HoldingsOf(LedgerAccount.Warehouse(victimId)).CountOf(Adena);
        total += bench.World.Ledger.HoldingsOf(LedgerAccount.Inventory(otherId)).CountOf(Adena);
        total += AdenaOnGround(bench);
        return total;
    }

    static void AssertAdenaConservation(WorldBench bench, Rig rig, int victimId, int otherId, long expected)
    {
        long ledger = AdenaLedgerTotal(bench, victimId, otherId);
        long store = AdenaInStore(rig, victimId) + AdenaInStore(rig, otherId);
        Assert.Equal(expected, ledger);
        Assert.Equal(expected, store);
    }

    static async Task<EconomyReconcileReport> ReconcileBlockedOneSecondAsync(WorldBench bench)
    {
        var blocked = await Task.Run(() => bench.World.ReconcileEconomyFlushed("blocked-1s", TimeSpan.FromSeconds(1)))
            .WaitAsync(TimeSpan.FromSeconds(15));
        return blocked;
    }

    static Task<EconomyReconcileReport> StartRacingReconcileAsync(WorldBench bench) =>
        Task.Run(() => bench.World.ReconcileEconomyFlushed("racing-15s", TimeSpan.FromSeconds(15)));

    [Fact]
    public async Task Disconnect_reconcile_while_logout_commit_is_blocked_stays_not_quiescent_then_cleans_up()
    {
        var rig = new Rig();
        var bench = Boot(rig);
        bench.World.StartEconomyPersist();
        var a = await bench.EnterAsync("dba", "DbA",
            items: [new StoredItem(Adena, 5000, -1), new StoredItem(Scroll, 40, -1)], x: 0, y: 0, z: 0);
        int characterId = a.ObjectId;
        long scrollTotalBefore = bench.World.Ledger.HoldingsOf(LedgerAccount.Inventory(characterId)).CountOf(Scroll)
            + bench.World.Ledger.HoldingsOf(LedgerAccount.Warehouse(characterId)).CountOf(Scroll);

        var gate = new ManualResetEventSlim(false);
        Task<string?>? grant = null;
        Task? leave = null;
        try
        {
            rig.Store.ResetEnteredSignal();
            rig.Store.Gate = gate;

            grant = bench.World.TryGiveItemAsync(a.Session, Adena, 11, CancellationToken.None);
            leave = bench.World.LeaveAsync(a.Session, CancellationToken.None);
            bench.World.StepSimulationWithoutEconomyWait();
            Assert.True(
                SpinWait.SpinUntil(() =>
                {
                    if (!rig.Store.Entered.IsSet)
                        bench.World.StepSimulationWithoutEconomyWait();
                    return rig.Store.Entered.IsSet;
                }, TimeSpan.FromSeconds(10)),
                "logout economy commit never reached the store");

            var blocked = bench.World.ReconcileEconomy("while-logout-blocked");
            Assert.True(blocked.Violations.Exists(v => v.Code == EconomyReconcileViolation.NotQuiescent),
                blocked.Summary + Environment.NewLine + string.Join(Environment.NewLine, blocked.Violations));
            var blockedFlush = bench.World.ReconcileEconomyFlushed("while-logout-blocked-flush", TimeSpan.FromSeconds(10));
            Assert.True(blockedFlush.Violations.Exists(v => v.Code == EconomyReconcileViolation.NotQuiescent),
                blockedFlush.Summary + Environment.NewLine + string.Join(Environment.NewLine, blockedFlush.Violations));
        }
        finally
        {
            rig.Store.Gate = null;
            if (!gate.IsSet)
                gate.Set();
            if (grant != null && leave != null)
                await WaitAllWithStepsAsync(bench, [grant, leave], TimeSpan.FromSeconds(60));
            gate.Dispose();
        }

        Assert.True(SpinWait.SpinUntil(() => bench.World.EconomyPersistPending == 0, TimeSpan.FromSeconds(30)));

        bench.World.ReconcileEconomyFlushed("after-blocked-release").ThrowIfViolations();
        Assert.True(bench.World.FlushLedgerOnShutdown(TimeSpan.FromSeconds(60)));
        bench.World.StopEconomyPersist();

        long scrollTotalAfter = bench.World.Ledger.HoldingsOf(LedgerAccount.Inventory(characterId)).CountOf(Scroll)
            + bench.World.Ledger.HoldingsOf(LedgerAccount.Warehouse(characterId)).CountOf(Scroll);
        Assert.Equal(scrollTotalBefore, scrollTotalAfter);
    }

    [Fact]
    public async Task Disconnecting_while_its_economy_commit_is_in_flight_loses_and_duplicates_nothing()
    {
        var rig = new Rig();
        var bench = Boot(rig);
        var other = await bench.EnterAsync("dco", "DcO", items: [new StoredItem(Adena, 10, -1)], x: 20, y: 0, z: 0);
        var a = await bench.EnterAsync("dca", "DcA",
            items: [new StoredItem(Adena, 5000, -1), new StoredItem(Scroll, 40, -1)], x: 0, y: 0, z: 0);
        int characterId = a.ObjectId;

        await using (var live = new Live(bench))
        {
            for (int round = 0; round < 10; round++)
            {
                await ShowWarehouseAsync(live, a);
                Assert.Null(await live.Run(a, new BypassCommand(0, $"npc_{KeeperObjectId}_DepositP")));
                int scrolls = a.Slot(Scroll);
                int adena = a.Slot(Adena);
                var player = a;
                var results = await Race(
                    () => live.Run(player, new WarehouseDepositCommand(KeeperObjectId, [new WarehouseLine(scrolls, 1)])),
                    () => live.Run(player, new DropItemCommand(adena, 7, 10, 0, 0)),
                    () => bench.World.TryGiveItemAsync(player.Session, Adena, 11, CancellationToken.None),
                    async () =>
                    {
                        await bench.World.LeaveAsync(player.Session, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));
                        return null;
                    });
                Assert.False(a.Session.InWorld);
                foreach (int ground in GroundStacks(bench))
                    Assert.Null(await live.Run(other, new PickupCommand(ground)));
                bench.World.ReconcileEconomyFlushed($"disconnect-{round} ({string.Join(",", results)})").ThrowIfViolations();
                a = await ReenterAsync(bench, a);
            }

            await bench.World.LeaveAsync(a.Session, CancellationToken.None);
        }

        var bag = bench.World.Ledger.HoldingsOf(LedgerAccount.Inventory(characterId));
        var warehouse = bench.World.Ledger.HoldingsOf(LedgerAccount.Warehouse(characterId));
        Assert.Equal(40, bag.CountOf(Scroll) + warehouse.CountOf(Scroll));

        var second = rig.Boot();
        EconomyReconcileTests.Reconciled(second, "after-restart");
        Assert.True(second.World.Ledger.HoldingsOf(LedgerAccount.Inventory(characterId)).SameAs(bag));
        Assert.True(second.World.Ledger.HoldingsOf(LedgerAccount.Warehouse(characterId)).SameAs(warehouse));
    }
}
