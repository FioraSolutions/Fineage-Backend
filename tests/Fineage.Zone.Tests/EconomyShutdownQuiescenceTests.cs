using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Economy;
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
    public async Task Permanent_commit_failure_finishes_within_budget_and_stays_dirty()
    {
        var rig = new Rig();
        var bench = rig.Boot();
        var player = await bench.EnterAsync("pf1", "Pf1", items: [new StoredItem(Adena, 200, -1)], x: 0, y: 0, z: 0);
        rig.Store.FailCommits = true;
        Assert.Null(await bench.World.TryGiveItemAsync(player.Session, Adena, 9, CancellationToken.None));
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Assert.False(bench.World.FlushEconomyForReconcile(TimeSpan.FromSeconds(2)));
        sw.Stop();
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5));

        var dirty = bench.World.DescribeEconomyDirty();
        Assert.False(dirty.IsQuiescent);
        Assert.True(dirty.DirtyInventories > 0 || dirty.LedgerPendingFlush > 0);

        var report = bench.World.ReconcileEconomy("permanent-fail");
        var notQuiet = Assert.Single(report.Violations, v => v.Code == EconomyReconcileViolation.NotQuiescent);
        Assert.Contains("dirty-inventories=", notQuiet.Detail, StringComparison.Ordinal);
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
    }
}