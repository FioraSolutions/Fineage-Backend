using Fineage.Accounts;
using Fineage.Login;
using Fineage.Testing;
using Fineage.Game.Economy;
using Fineage.Game.Services;
using Fineage.Protocol;
using Fineage.Zone.World;
using Xunit;
using Rig = Fineage.Zone.Tests.EconomyReconcileTests.Rig;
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

    /// <summary>#1477 Case A: a step economy commit is blocked, then logout; reconcile only after detach.</summary>
    [Fact]
    public async Task Case_A_reconcile_flush_while_blocked_step_commit_then_logout_cleans_up()
    {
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
        rig.Store.Gate = gate;
        rig.Store.GateWhen = null;
        rig.Store.ResetEnteredSignal();

        var deposit = bench.World.ExecuteAsync(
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

        var drop = bench.World.ExecuteAsync(a.Session, new DropItemCommand(adena, 7, 10, 0, 0), CancellationToken.None);
        var grant = bench.World.TryGiveItemAsync(a.Session, Adena, 11, CancellationToken.None);
        var leave = bench.World.LeaveAsync(a.Session, CancellationToken.None);
        await PumpUntilDetachedAsync(bench, a.Session, TimeSpan.FromSeconds(30));
        Assert.False(a.Session.InWorld, "player did not detach before reconcile");

        try
        {
            await RunBlockedThenRacingReconcileAsync(bench, gate, rig, storeMayLagWhileGated: true);
            await WaitAllWithStepsAsync(bench, [deposit, drop, grant, leave], TimeSpan.FromSeconds(120));
            Assert.True(
                SpinWait.SpinUntil(() => bench.World.EconomyPersistPending == 0, TimeSpan.FromSeconds(30)),
                "economy batches still pending: " + bench.World.DescribeEconomyDirty());
            foreach (int ground in GroundStacks(bench))
                Assert.Null(await RunSteppedAsync(bench, other, new PickupCommand(ground)));
        }
        finally
        {
            rig.Store.Gate = null;
            if (!gate.IsSet)
                gate.Set();
            gate.Dispose();
        }

        AssertScrollConservation(bench, rig, victimId, other.ObjectId, expectedScrolls);
        bench.World.ReconcileEconomyFlushed("case-a-after-release").ThrowIfViolations();
        a = await ReenterAsync(bench, a);
        AssertScrollConservation(bench, rig, victimId, other.ObjectId, expectedScrolls);
    }

    /// <summary>#1477 Case B: sibling economy commits land, then logout commit alone is gated.</summary>
    [Fact]
    public async Task Case_B_reconcile_flush_while_logout_commit_blocked_after_sibling_economy_landed()
    {
        var rig = new Rig();
        var bench = Boot(rig);
        var other = await bench.EnterAsync("cbo", "CbO", items: [new StoredItem(Adena, 10, -1)], x: 20, y: 0, z: 0);
        var a = await bench.EnterAsync("cba", "CbA",
            items: [new StoredItem(Adena, 5000, -1), new StoredItem(Scroll, 40, -1)], x: 0, y: 0, z: 0);
        int victimId = a.ObjectId;
        const long expectedScrolls = 40;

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
        rig.Store.Gate = gate;
        rig.Store.GateWhen = bags => bags.Any(b => b.CharacterId == victimId);
        rig.Store.ResetEnteredSignal();

        var leave = bench.World.LeaveAsync(a.Session, CancellationToken.None);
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

        try
        {
            await RunBlockedThenRacingReconcileAsync(bench, gate, rig, storeMayLagWhileGated: false);
            await leave.WaitAsync(TimeSpan.FromSeconds(60));
            Assert.True(
                SpinWait.SpinUntil(() => bench.World.EconomyPersistPending == 0, TimeSpan.FromSeconds(30)),
                "economy batches still pending: " + bench.World.DescribeEconomyDirty());
            foreach (int ground in GroundStacks(bench))
                Assert.Null(await RunSteppedAsync(bench, other, new PickupCommand(ground)));
        }
        finally
        {
            rig.Store.Gate = null;
            rig.Store.GateWhen = null;
            if (!gate.IsSet)
                gate.Set();
            gate.Dispose();
        }

        AssertScrollConservation(bench, rig, victimId, other.ObjectId, expectedScrolls);
        bench.World.ReconcileEconomyFlushed("case-b-after-release").ThrowIfViolations();
        a = await ReenterAsync(bench, a);
        AssertScrollConservation(bench, rig, victimId, other.ObjectId, expectedScrolls);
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

    /// <summary>
    /// Blocked flush while the store gate holds a worker: ledger can reflect applied commands before the store.
    /// </summary>
    static void AssertBlockedReconcileWhileGated(EconomyReconcileReport report, bool storeMayLag)
    {
        Assert.False(report.Ok, report.Summary + Environment.NewLine + string.Join(Environment.NewLine, report.Violations));
        Assert.Contains(report.Violations, v => v.Code == EconomyReconcileViolation.NotQuiescent);
        if (storeMayLag)
        {
            foreach (var violation in report.Violations)
            {
                Assert.True(
                    violation.Code == EconomyReconcileViolation.NotQuiescent
                    || violation.Code == EconomyReconcileViolation.StoreDivergence,
                    violation.ToString());
            }
            Assert.DoesNotContain(report.Violations, v => v.Code == EconomyReconcileViolation.PieceInTwoPlaces);
            Assert.DoesNotContain(report.Violations, v => v.Code == EconomyReconcileViolation.LiveDivergence);
            Assert.DoesNotContain(report.Violations, v => v.Code == EconomyReconcileViolation.LedgerInvariant);
        }
        else
        {
            AssertOnlyNotQuiescent(report);
        }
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

    static async Task RunBlockedThenRacingReconcileAsync(
        WorldBench bench, ManualResetEventSlim gate, Rig rig, bool storeMayLagWhileGated)
    {
        Assert.Equal(0, bench.World.DescribeEconomyDirty().DirtyOfflineBags);

        var blocked = await Task.Run(() => bench.World.ReconcileEconomyFlushed("blocked-1s", TimeSpan.FromSeconds(1)))
            .WaitAsync(TimeSpan.FromSeconds(15));
        AssertBlockedReconcileWhileGated(blocked, storeMayLagWhileGated);
        Assert.Equal(0, bench.World.DescribeEconomyDirty().DirtyOfflineBags);

        var racing = Task.Run(() => bench.World.ReconcileEconomyFlushed("racing-15s", TimeSpan.FromSeconds(15)));
        await Task.Delay(250).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(racing.IsCompleted, "racing reconcile finished before the store gate opened");
        Assert.False(gate.IsSet, "gate must still be closed while racing reconcile waits");

        rig.Store.Gate = null;
        gate.Set();

        using var racingWait = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (!racing.IsCompleted)
        {
            bench.World.StepSimulationWithoutEconomyWait();
            await Task.Delay(1, racingWait.Token);
        }

        var racingReport = await racing;
        racingReport.ThrowIfViolations();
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
