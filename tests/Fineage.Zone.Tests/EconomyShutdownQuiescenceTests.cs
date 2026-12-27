using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Economy;
using Fineage.Game.Services;
using Fineage.Protocol;
using Fineage.Zone.World;
using Xunit;
using Rig = Fineage.Zone.Tests.EconomyReconcileTests.Rig;
using static Fineage.Zone.Tests.EconomyReconcileTests;
using static Fineage.Zone.Tests.StoredStateAuditTests;

namespace Fineage.Zone.Tests;

/// <summary>#1477: shutdown and reconcile must drain persist completions and retry failed batches until quiescent.</summary>
public sealed class EconomyShutdownQuiescenceTests
{
    const int Adena = 57;
    const int KeeperObjectId = 61001;
    const int Scroll = 736;

    static async Task StopSimulationAsync(WorldBench bench)
    {
        using var stop = new CancellationTokenSource();
        bench.World.StartSimulation(stop.Token);
        stop.Cancel();
        await bench.World.WaitSimulationAsync().WaitAsync(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task Simulation_shutdown_after_logout_state_flushes_leaves_economy_quiescent_without_extra_flush()
    {
        var bench = new Rig().Boot();
        var player = await bench.EnterAsync("sd1", "Sd1", items: [new StoredItem(Adena, 100, -1)], x: 0, y: 0, z: 0);
        await bench.World.LeaveAsync(player.Session, CancellationToken.None);
        await StopSimulationAsync(bench);

        Assert.True(bench.World.DescribeEconomyDirty().IsQuiescent);
        Assert.False(bench.World.HasDirtyEconomy());
        var report = bench.World.ReconcileEconomy("after-sim-stop");
        report.ThrowIfViolations();
    }

    [Fact]
    public async Task One_failed_commit_before_drain_retries_once_and_persists_exactly_once()
    {
        var rig = new Rig();
        var bench = rig.Boot();
        var player = await bench.EnterAsync("sf1", "Sf1", items: [new StoredItem(Adena, 500, -1)], x: 0, y: 0, z: 0);
        long before = rig.Store.Inner.FindByCharacterId(player.ObjectId)!.Items!.Where(r => r.ItemId == Adena).Sum(r => (long)r.Count);
        int journalBefore = rig.Durable.Count;
        int failOnce = 0;
        rig.Store.Gate = new ManualResetEventSlim(false);
        rig.Store.FailWhen = _ => Interlocked.CompareExchange(ref failOnce, 1, 0) == 0;

        int adenaSlot = player.Slot(Adena);
        var drop = bench.World.ExecuteAsync(
            player.Session, new DropItemCommand(adenaSlot, 7, 0, 0, 0), CancellationToken.None);
        bench.World.StepSimulationWithoutEconomyWait();
        Assert.True(rig.Store.Entered.Wait(TimeSpan.FromSeconds(10)), "economy commit never started");
        var gate = rig.Store.Gate;
        rig.Store.Gate = null;
        gate!.Set();
        Assert.True(SpinWait.SpinUntil(() => rig.Store.Failed > 0, TimeSpan.FromSeconds(10)));
        Assert.Equal(1, failOnce);
        Assert.Equal(journalBefore, rig.Durable.Count);
        rig.Store.FailWhen = null;

        Assert.True(bench.World.FlushEconomyForReconcile(TimeSpan.FromSeconds(10)));

        long after = rig.Store.Inner.FindByCharacterId(player.ObjectId)!.Items!.Where(r => r.ItemId == Adena).Sum(r => (long)r.Count);
        Assert.Equal(before - 7, after);
        var newEntries = rig.Durable.Skip(journalBefore).ToList();
        Assert.NotEmpty(newEntries);
        Assert.Equal(newEntries.Count, newEntries.Select(e => e.Position).Distinct().Count());

        var second = rig.Boot();
        EconomyReconcileTests.Reconciled(second, "after-restart");
        Assert.Equal(after, second.World.Ledger.HoldingsOf(LedgerAccount.Inventory(player.ObjectId)).CountOf(Adena));
    }

    [Fact]
    public async Task Permanent_commit_failure_makes_exactly_five_store_attempts_within_five_seconds()
    {
        var rig = new Rig();
        var bench = rig.Boot();
        var player = await bench.EnterAsync("pf1", "Pf1", items: [new StoredItem(Adena, 200, -1)], x: 0, y: 0, z: 0);
        rig.Store.FailCommits = true;
        Assert.Null(await bench.World.TryGiveItemAsync(player.Session, Adena, 9, CancellationToken.None));
        int commitsBefore = rig.Store.EconomyCommitInvocations;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Assert.False(bench.World.FlushLedgerOnShutdown(TimeSpan.FromSeconds(30)));
        sw.Stop();
        Assert.Equal(5, rig.Store.EconomyCommitInvocations - commitsBefore);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), $"flush took {sw.Elapsed.TotalSeconds:0.##}s, expected bounded retries not the full budget");

        var dirty = bench.World.DescribeEconomyDirty();
        Assert.False(dirty.IsQuiescent);
        Assert.True(dirty.DirtyInventories > 0 || dirty.LedgerPendingFlush > 0);
    }

    [Fact]
    public async Task Quiesce_stops_when_economy_snapshot_never_cleans_without_store_errors()
    {
        var rig = new Rig();
        var bench = rig.Boot();
        var player = await bench.EnterAsync("np2", "Np2", items: [new StoredItem(Adena, 40, -1)], x: 0, y: 0, z: 0);
        bench.World.StartEconomyPersist();
        var reservations = bench.World.EconomyReservations!;
        Assert.True(reservations.TryReserve([player.ObjectId]));
        Assert.Null(await bench.World.TryGiveItemAsync(player.Session, Adena, 3, CancellationToken.None));
        var before = bench.World.DescribeEconomyDirty();
        Assert.True(before.DirtyInventories > 0 || before.LedgerPendingFlush > 0);

        int commitsBefore = rig.Store.EconomyCommitInvocations;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Assert.False(bench.World.FlushLedgerOnShutdown(TimeSpan.FromSeconds(30)));
        sw.Stop();
        Assert.Equal(0, rig.Store.EconomyCommitInvocations - commitsBefore);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5));
        Assert.False(bench.World.DescribeEconomyDirty().IsQuiescent);

        reservations.Release([player.ObjectId]);
        bench.World.StopEconomyPersist();
    }

    [Fact]
    public async Task Reconcile_flush_does_not_promote_detached_dirty_into_offline_bags()
    {
        var rig = new Rig();
        var bench = rig.Boot();
        var player = await bench.EnterAsync("np1", "Np1", items: [new StoredItem(Adena, 80, -1)], x: 0, y: 0, z: 0);
        await bench.World.LeaveAsync(player.Session, CancellationToken.None);
        var staged = new PlayerInventory(bench.Game.Items);
        staged.Add(Adena, 95);
        bench.World.StageDeferredInventory(player.Session, staged);

        rig.Store.FailCommits = true;
        Assert.False(bench.World.FlushEconomyForReconcile(TimeSpan.FromSeconds(2)));

        var dirty = bench.World.DescribeEconomyDirty();
        Assert.Equal(1, dirty.DirtyInventories);
        Assert.Equal(0, dirty.DirtyOfflineBags);
    }

    [Fact]
    public async Task Reconcile_flush_prefers_live_inventory_over_stale_offline_bag()
    {
        var rig = new Rig();
        var bench = rig.Boot();
        var player = await bench.EnterAsync("lw1", "Lw1", items: [new StoredItem(Adena, 100, -1)], x: 0, y: 0, z: 0);
        bench.World.QueueOfflineEconomyBag(new EconomyBagWrite(player.Session.Account, player.ObjectId)
        {
            Inventory = [new StoredItem(Adena, 100, -1)],
        });
        var destroy = bench.World.ExecuteAsync(
            player.Session, new DestroyItemCommand(player.Slot(Adena), 40), CancellationToken.None);
        bench.World.StepSimulation();
        Assert.Null(await destroy);

        Assert.True(bench.World.FlushEconomyForReconcile(TimeSpan.FromSeconds(10)));

        long after = rig.Store.Inner.FindByCharacterId(player.ObjectId)!.Items!
            .Where(r => r.ItemId == Adena).Sum(r => (long)r.Count);
        Assert.Equal(60, after);
    }

    [Fact]
    public async Task Shutdown_flush_after_workers_stop_persists_mutation_and_survives_restart()
    {
        var rig = new Rig();
        var bench = rig.Boot();
        var player = await bench.EnterAsync("ss1", "Ss1", items: [new StoredItem(Adena, 100, -1)], x: 0, y: 0, z: 0);
        bench.World.StopEconomyPersist();
        Assert.Null(await bench.World.TryGiveItemAsync(player.Session, Adena, 25, CancellationToken.None));
        Assert.True(bench.World.FlushLedgerOnShutdown(TimeSpan.FromSeconds(10)));
        Assert.True(bench.World.DescribeEconomyDirty().IsQuiescent);

        long after = rig.Store.Inner.FindByCharacterId(player.ObjectId)!.Items!
            .Where(r => r.ItemId == Adena).Sum(r => (long)r.Count);
        Assert.Equal(125, after);

        var second = rig.Boot();
        Reconciled(second, "after-shutdown-restart");
        Assert.Equal(125, second.World.Ledger.HoldingsOf(LedgerAccount.Inventory(player.ObjectId)).CountOf(Adena));
    }

    [Fact]
    public async Task Shutdown_offline_queue_and_promote_keep_newest_inventory()
    {
        var rig = new Rig();
        var bench = rig.Boot();
        var player = await bench.EnterAsync("ob1", "Ob1", items: [new StoredItem(Adena, 10, -1)], x: 0, y: 0, z: 0);
        await bench.World.LeaveAsync(player.Session, CancellationToken.None);
        bench.World.QueueOfflineEconomyBag(new EconomyBagWrite(player.Session.Account, player.ObjectId)
        {
            Inventory = [new StoredItem(Adena, 100, -1)],
        });
        bench.World.QueueOfflineEconomyBag(new EconomyBagWrite(player.Session.Account, player.ObjectId)
        {
            Inventory = [new StoredItem(Adena, 200, -1)],
        });
        var staged = new PlayerInventory(bench.Game.Items);
        staged.Add(Adena, 175);
        bench.World.StageDeferredInventory(player.Session, staged);

        Assert.True(bench.World.FlushLedgerOnShutdown(TimeSpan.FromSeconds(10)));

        long after = rig.Store.Inner.FindByCharacterId(player.ObjectId)!.Items!
            .Where(r => r.ItemId == Adena).Sum(r => (long)r.Count);
        Assert.Equal(175, after);
    }

    [Fact]
    public async Task Simulation_shutdown_promotes_inventory_and_warehouse_after_restart()
    {
        const string account = "prom";
        var rig = new Rig();
        var bench = rig.Boot();
        var player = await bench.EnterAsync(
            account, "Prom",
            items: [new StoredItem(Adena, 1000, -1), new StoredItem(Scroll, 10, -1)],
            x: 0, y: 0, z: 0);

        Assert.Null(await player.Talk(KeeperObjectId));
        Assert.Null(await player.BypassAsync(0, $"npc_{KeeperObjectId}_Chat 1"));
        Assert.Null(await player.BypassAsync(0, $"npc_{KeeperObjectId}_DepositP"));
        var scrolls = player.Player.Inventory!.Items.Single(item => item.ItemId == Scroll);
        Assert.Null(await player.Deposit(KeeperObjectId, (scrolls.ObjectId, 4)));

        rig.Store.FailCommits = true;
        Assert.Null(await bench.World.TryGiveItemAsync(player.Session, Adena, 25, CancellationToken.None));
        var moreScrolls = player.Player.Inventory.Items.Single(item => item.ItemId == Scroll);
        Assert.Null(await player.Deposit(KeeperObjectId, (moreScrolls.ObjectId, 2)));
        rig.Store.FailCommits = false;

        await StopSimulationAsync(bench);

        var row = rig.Store.Inner.FindById(account, player.ObjectId)!;
        long adenaInStore = row.Items!.Where(r => r.ItemId == Adena).Sum(r => (long)r.Count);
        long scrollInInv = row.Items.Where(r => r.ItemId == Scroll).Sum(r => (long)r.Count);
        long scrollInWarehouse = row.Warehouse!.Where(r => r.ItemId == Scroll).Sum(r => (long)r.Count);
        Assert.Equal(10 - 4 - 2, scrollInInv);
        Assert.Equal(6, scrollInWarehouse);
        Assert.Equal(965, adenaInStore);

        var second = rig.Boot();
        Reconciled(second, "after-promotion-restart");
        Assert.Equal(adenaInStore, second.World.Ledger.HoldingsOf(LedgerAccount.Inventory(player.ObjectId)).CountOf(Adena));
        Assert.Equal(scrollInInv, second.World.Ledger.HoldingsOf(LedgerAccount.Inventory(player.ObjectId)).CountOf(Scroll));
        Assert.Equal(scrollInWarehouse, second.World.Ledger.HoldingsOf(LedgerAccount.Warehouse(player.ObjectId)).CountOf(Scroll));
    }

    [Fact]
    public async Task Shutdown_flush_promotes_detached_dirty_warehouse_and_freight()
    {
        const string account = "dwf";
        var rig = new Rig();
        var bench = rig.Boot();
        var player = await bench.EnterAsync(
            account, "Dwf",
            items: [new StoredItem(Adena, 5000, -1), new StoredItem(Scroll, 10, -1)],
            x: 0, y: 0, z: 0);

        Assert.Null(await player.Talk(KeeperObjectId));
        Assert.Null(await player.BypassAsync(0, $"npc_{KeeperObjectId}_Chat 1"));
        Assert.Null(await player.BypassAsync(0, $"npc_{KeeperObjectId}_DepositP"));
        var scrolls = player.Player.Inventory!.Items.Single(item => item.ItemId == Scroll);
        Assert.Null(await player.Deposit(KeeperObjectId, (scrolls.ObjectId, 4)));
        Assert.True(bench.World.FlushEconomyForReconcile(TimeSpan.FromSeconds(10)));

        await bench.World.LeaveAsync(player.Session, CancellationToken.None);

        player.Player.Warehouse!.Add(Scroll, 2, 0, out _);
        bench.World.StageDirtyWarehouse(player.ObjectId, player.Player);
        var freight = bench.World.CreatePrivateWarehouse();
        freight.Add(Scroll, 3, 0, out _);
        player.Player.Freight = freight;
        bench.World.StageDirtyFreight(player.ObjectId, player.Player);

        var stale = rig.Store.Inner.FindById(account, player.ObjectId)!;
        Assert.Equal(4, stale.Warehouse!.Where(r => r.ItemId == Scroll).Sum(r => (long)r.Count));
        Assert.True(stale.Freight == null || stale.Freight.Count == 0);

        Assert.True(bench.World.FlushLedgerOnShutdown(TimeSpan.FromSeconds(10)));

        var row = rig.Store.Inner.FindById(account, player.ObjectId)!;
        Assert.Equal(6, row.Warehouse!.Where(r => r.ItemId == Scroll).Sum(r => (long)r.Count));
        Assert.Equal(3, row.Freight!.Where(r => r.ItemId == Scroll).Sum(r => (long)r.Count));
    }

    [Fact]
    public async Task Shutdown_flush_commits_queued_offline_freight_bag()
    {
        var rig = new Rig();
        var bench = rig.Boot();
        var player = await bench.EnterAsync("fr1", "Fr1", items: [new StoredItem(Scroll, 5, -1)], x: 0, y: 0, z: 0);
        await bench.World.LeaveAsync(player.Session, CancellationToken.None);
        bench.World.QueueOfflineEconomyBag(new EconomyBagWrite(player.Session.Account, player.ObjectId)
        {
            Freight = [new StoredItem(Scroll, 3, -1)],
        });
        Assert.True(bench.World.FlushLedgerOnShutdown(TimeSpan.FromSeconds(10)));
        Assert.Equal(3, rig.Store.Inner.FindById(player.Session.Account, player.ObjectId)!.Freight!
            .Where(r => r.ItemId == Scroll).Sum(r => (long)r.Count));
    }

    [Fact]
    public async Task Shutdown_flush_failure_is_bounded_and_carried_replies_fail_closed()
    {
        var rig = new Rig();
        var bench = rig.Boot();
        var player = await bench.EnterAsync("sf2", "Sf2", items: [new StoredItem(Adena, 50, -1)], x: 0, y: 0, z: 0);
        bench.World.StartEconomyPersist();
        var reservations = bench.World.EconomyReservations!;
        Assert.True(reservations.TryReserve([player.ObjectId]));
        var destroyed = bench.World.ExecuteAsync(
            player.Session, new DestroyItemCommand(player.Slot(Adena), 1), CancellationToken.None);
        bench.World.StepSimulation();
        Assert.False(destroyed.IsCompleted);
        Assert.Equal(1, bench.World.EconomyCarriedReplyCount);

        rig.Store.FailCommits = true;
        bench.World.StopEconomyPersist();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Assert.False(bench.World.FlushLedgerOnShutdown(TimeSpan.FromSeconds(3)));
        sw.Stop();
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(8), "failed flush must stop after bounded attempts, not spin for the full budget");

        bench.World.AnswerCarriedEconomyRepliesOnShutdown(economyFlushSucceeded: false);
        Assert.True(destroyed.IsCompleted);
        Assert.Equal(ZoneWorld.EconomyCommitFailed, await destroyed);
        Assert.True(bench.World.HasDirtyEconomy());

        reservations.Release([player.ObjectId]);
        bench.World.StopEconomyPersist();
    }

    [Fact]
    public async Task Economy_commit_that_lands_in_store_then_throws_is_not_duplicated_on_retry()
    {
        var rig = new Rig();
        var bench = rig.Boot();
        var player = await bench.EnterAsync("id1", "Id1", items: [new StoredItem(Adena, 500, -1)], x: 0, y: 0, z: 0);
        long before = rig.Store.Inner.FindByCharacterId(player.ObjectId)!.Items!
            .Where(r => r.ItemId == Adena).Sum(r => (long)r.Count);
        int journalBefore = rig.Durable.Count;

        rig.Store.ThrowAfterInnerCommit = true;
        Assert.Null(await bench.World.TryGiveItemAsync(player.Session, Adena, 11, CancellationToken.None));
        Assert.False(bench.World.FlushEconomyForReconcile(TimeSpan.FromSeconds(10)));

        long mid = rig.Store.Inner.FindByCharacterId(player.ObjectId)!.Items!
            .Where(r => r.ItemId == Adena).Sum(r => (long)r.Count);
        Assert.Equal(before + 11, mid);

        rig.Store.ThrowAfterInnerCommit = false;
        Assert.True(bench.World.FlushEconomyForReconcile(TimeSpan.FromSeconds(10)));

        long after = rig.Store.Inner.FindByCharacterId(player.ObjectId)!.Items!
            .Where(r => r.ItemId == Adena).Sum(r => (long)r.Count);
        Assert.Equal(before + 11, after);
        var newEntries = rig.Durable.Skip(journalBefore).ToList();
        Assert.NotEmpty(newEntries);
        Assert.Equal(newEntries.Count, newEntries.Select(e => e.Position).Distinct().Count());

        var second = rig.Boot();
        Reconciled(second, "after-save-then-throw-restart");
        Assert.Equal(before + 11, second.World.Ledger.HoldingsOf(LedgerAccount.Inventory(player.ObjectId)).CountOf(Adena));
    }
}