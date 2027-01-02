using System.Diagnostics;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Fineage.Accounts;
using Fineage.Game.Economy;
using Fineage.Game.Services;
using Fineage.Login;
using Fineage.Zone;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

[CollectionDefinition(nameof(SameSessionReenterBarrierTests), DisableParallelization = true)]
public sealed class SameSessionReenterBarrierTestsCollection : ICollectionFixture<object?>
{
}

[Collection(nameof(SameSessionReenterBarrierTests))]
public sealed class SameSessionReenterBarrierTests
{
    const int Adena = WarehouseRules.AdenaItemId;

    [Fact]
    public void Forbid_sync_account_store_throws_before_inner_store_on_simulation_thread()
    {
        var affinity = new WorldAffinity();
        var guard = new SimulationSyncIoGuard(affinity);
        var inner = MemoryAccountStore.InMemory();
        IAccountStore accounts = SimulationGuardedAccountStore.Wrap(inner, guard, forbidSyncIoOnSimulationThread: true);

        using (affinity.Step())
        {
            SimulationThreadMarker.Enter();
            try
            {
                using (guard.EnterScope())
                {
                    var ex = Assert.Throws<InvalidOperationException>(() => accounts.AccountExists("probe"));
                    Assert.Contains("forbidden", ex.Message, StringComparison.OrdinalIgnoreCase);
                }
            }
            finally
            {
                SimulationThreadMarker.Exit();
            }
        }

        Assert.False(inner.AccountExists("probe"));
    }

    [Fact]
    public async Task Driven_world_same_session_reenter_flushes_without_sim_step_store_reads()
    {
        var bench = new WorldBench(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            forbidSyncAccountStoreOnSimulationThread: true);
        bench.World.StartPersistWorkers();
        var player = await bench.EnterAsync(items: [new StoredItem(Adena, 10, -1)]);
        Assert.Null(await player.World.TryGiveItemAsync(player.Session, Adena, 5, CancellationToken.None));
        Assert.True(bench.World.DrainEconomyPersist());

        bench.World.DriveRegenAffinity();
        using var shutdown = new CancellationTokenSource();
        bench.World.StartSimulation(shutdown.Token);
        try
        {
            Assert.True(await player.World.TryEnterAsync(player.Session, CancellationToken.None));
            bench.World.RunOnWorldThread(() =>
            {
                Assert.True(bench.World.TryGetLivePlayer(player.Session, out var live));
                Assert.Equal(15, live.Inventory!.CountOf(Adena));
            });
        }
        finally
        {
            shutdown.Cancel();
        }
    }

    [Fact]
    public async Task Slow_economy_persist_during_reenter_does_not_block_other_players_steps()
    {
        var delay = new DelayingAccountStore(TimeSpan.FromSeconds(3));
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, accounts: delay.Store, store: delay.Inner);
        bench.World.StartPersistWorkers();
        var slow = await bench.EnterAsync("slow", "Slow", items: [new StoredItem(Adena, 1, -1)]);
        var fast = await bench.EnterAsync("fast", "Fast", items: [new StoredItem(Adena, 1, -1)]);
        Assert.Null(await bench.World.TryGiveItemAsync(slow.Session, Adena, 1, CancellationToken.None));

        bench.World.DriveRegenAffinity();
        using var shutdown = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var pump = Task.Run(() => bench.World.PumpCommandsAsync(shutdown.Token), CancellationToken.None);
        try
        {
            delay.Armed = true;
            var reenter = slow.World.TryEnterAsync(slow.Session, CancellationToken.None);
            long worstStepMs = 0;
            while (!reenter.IsCompleted && !shutdown.IsCancellationRequested)
            {
                long t0 = Stopwatch.GetTimestamp();
                bench.World.RunOnWorldThread(() => { });
                worstStepMs = Math.Max(worstStepMs, (long)Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
                await bench.World.ExecuteAsync(
                    fast.Session,
                    new MoveCommand(fast.Player.X + 10, fast.Player.Y, fast.Player.Z),
                    shutdown.Token);
            }

            Assert.True(await reenter.WaitAsync(TimeSpan.FromSeconds(12)));
            Assert.True(worstStepMs < 500, $"other players blocked {worstStepMs}ms on a step during slow re-enter");
        }
        finally
        {
            delay.Armed = false;
            await pump;
        }
    }

    [Fact]
    public async Task Ledger_flush_failure_refuses_reenter_then_second_enter_persists_new_bag_once()
    {
        var journal = new FlakyLedgerJournal(failuresBeforeSuccess: 0);
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, ledgerJournal: journal);
        var player = await bench.EnterAsync(items: [new StoredItem(Adena, 5, -1)]);
        player.Inventory.AddPieces(Adena, 9);
        Assert.Equal(14, player.Inventory.CountOf(Adena));
        bench.World.StageDeferredInventory(player.Session, player.Inventory);
        long tick = bench.Ledger.Entries[^1].Transaction.Id.Tick + 1;
        var bag = LedgerAccount.Inventory(player.ObjectId);
        var shop = LedgerAccount.Of(SystemAccount.NpcShop);
        Assert.True(bench.World.Ledger.Submit(new LedgerTransaction(
            new LedgerTxId(tick, 0),
            LedgerTxKind.Adjustment,
            0,
            0,
            0,
            [new LedgerPosting(shop, Adena, -1), new LedgerPosting(bag, Adena, 1)])).Ok);
        Assert.True(journal.PendingFlushCount > 0);

        journal.ArmFailures(1);
        bench.World.StartPersistWorkers();
        // Undriven world: PumpCommandsAsync races extra economy flushes against one armed journal failure.
        Assert.False(await bench.World.TryEnterAsync(player.Session, CancellationToken.None));
        Assert.Equal(5, player.Saved().Sum(row => row.ItemId == Adena ? row.Count : 0));
        Assert.False(player.Session.InWorld);
        Assert.True(bench.World.HasDeferredInventory(player.ObjectId));

        Assert.True(await bench.World.TryEnterAsync(player.Session, CancellationToken.None), player.Session.EnterRefusal);
        bench.World.RunOnWorldThread(() =>
        {
            Assert.True(bench.World.TryGetLivePlayer(player.Session, out var live));
            Assert.Equal(14, live.Inventory!.CountOf(Adena));
        });
        Assert.Equal(14, player.Saved().Sum(row => row.ItemId == Adena ? row.Count : 0));
        Assert.Single(player.Saved(), row => row.ItemId == Adena);
    }

    [Fact]
    public async Task Cancelled_barrier_wait_clears_flag_and_allows_a_later_enter()
    {
        var delay = new DelayingAccountStore(TimeSpan.FromSeconds(3));
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, accounts: delay.Store, store: delay.Inner);
        bench.World.StartPersistWorkers();
        bench.World.EnterChainBudget = TimeSpan.FromMilliseconds(800);
        var player = await bench.EnterAsync(items: [new StoredItem(Adena, 3, -1)]);
        Assert.Null(await player.World.TryGiveItemAsync(player.Session, Adena, 1, CancellationToken.None));

        bench.World.DriveRegenAffinity();
        using var shutdown = new CancellationTokenSource();
        var pump = bench.World.PumpCommandsAsync(shutdown.Token);
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        try
        {
            delay.Armed = true;
            bool entered;
            try
            {
                entered = await player.World.TryEnterAsync(player.Session, cancel.Token);
            }
            catch (OperationCanceledException)
            {
                entered = false;
            }

            Assert.False(entered);
            Assert.False(player.World.IsSameSessionReenterBarrierPending(player.ObjectId));
        }
        finally
        {
            delay.Armed = false;
            shutdown.Cancel();
            await pump;
        }

        bench.World.EnterChainBudget = TimeSpan.FromSeconds(10);
        Assert.True(bench.World.DrainEconomyPersist());

        using var shutdown2 = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var pump2 = player.World.PumpCommandsAsync(shutdown2.Token);
        try
        {
            Assert.True(
                await player.World.TryEnterAsync(player.Session, CancellationToken.None),
                player.Session.EnterRefusal);
            player.World.RunOnWorldThread(() =>
                Assert.True(player.World.TryGetLivePlayer(player.Session, out _)));
        }
        finally
        {
            shutdown2.Cancel();
            await pump2;
        }
    }

    [Fact]
    public async Task Concurrent_enter_requests_serialize_to_one_live_body()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        bench.World.StartPersistWorkers();
        var player = await bench.EnterAsync(items: [new StoredItem(Adena, 2, -1)]);
        bench.World.DriveRegenAffinity();
        using var shutdown = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var pump = bench.World.PumpCommandsAsync(shutdown.Token);
        try
        {
            var first = bench.World.TryEnterAsync(player.Session, CancellationToken.None);
            var second = bench.World.TryEnterAsync(player.Session, CancellationToken.None);
            bool[] results = await Task.WhenAll(first, second);
            Assert.True(results.All(r => r), "serialized re-enters both complete successfully");
            bench.World.RunOnWorldThread(() =>
                Assert.True(bench.World.TryGetLivePlayer(player.Session, out _)));
        }
        finally
        {
            shutdown.Cancel();
            await pump;
        }
    }

    [Fact]
    public async Task Step_queued_economy_journal_failure_refuses_reenter_then_second_enter_succeeds()
    {
        var journal = new FlakyLedgerJournal(failuresBeforeSuccess: 0);
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, ledgerJournal: journal);
        var player = await bench.EnterAsync(items: [new StoredItem(Adena, 8, -1)]);
        bench.World.StartPersistWorkers();
        journal.ArmFailures(2);
        _ = bench.World.ExecuteAsync(
            player.Session, new DestroyItemCommand(player.Slot(Adena), 1), CancellationToken.None);
        bench.World.StepSimulationWithoutEconomyWait();
        Assert.Equal(7, player.Inventory.CountOf(Adena));
        // Live-loop step leaves the failed commit on the worker; barrier re-enter refuses without a command pump.
        Assert.False(await bench.World.TryEnterAsync(player.Session, CancellationToken.None));
        Assert.Equal(8, player.Saved().Sum(row => row.ItemId == Adena ? row.Count : 0));

        Assert.True(await bench.World.TryEnterAsync(player.Session, CancellationToken.None), player.Session.EnterRefusal);
        bench.World.RunOnWorldThread(() =>
        {
            Assert.True(bench.World.TryGetLivePlayer(player.Session, out var live));
            Assert.Equal(7, live.Inventory!.CountOf(Adena));
        });
        Assert.Equal(7, player.Saved().Sum(row => row.ItemId == Adena ? row.Count : 0));
    }

    [Fact]
    public async Task Reenter_waits_when_persist_queue_is_full_then_succeeds_after_drain()
    {
        var gate = new GatedEconomyStore();
        var bench = new WorldBench(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            accounts: gate.Store,
            store: gate.Inner,
            economyPersistQueueCapacity: 2);
        bench.World.StartPersistWorkers();
        var blocking = await bench.EnterAsync("blk", "Blk", items: [new StoredItem(Adena, 1, -1)]);
        var waiting = await bench.EnterAsync("wait", "Wait", items: [new StoredItem(Adena, 2, -1)]);
        var reenter = await bench.EnterAsync("ren", "Ren", items: [new StoredItem(Adena, 3, -1)]);

        gate.Armed = true;
        _ = bench.World.ExecuteAsync(
            blocking.Session, new DestroyItemCommand(blocking.Slot(Adena), 1), CancellationToken.None);
        bench.World.StepSimulationWithoutEconomyWait();
        Assert.True(gate.Entered.Wait(TimeSpan.FromSeconds(10)), "the first economy batch never reached the store");
        _ = bench.World.ExecuteAsync(
            waiting.Session, new DestroyItemCommand(waiting.Slot(Adena), 1), CancellationToken.None);
        bench.World.StepSimulationWithoutEconomyWait();
        Assert.Null(await bench.World.TryGiveItemAsync(reenter.Session, Adena, 1, CancellationToken.None));

        bench.World.DriveRegenAffinity();
        using var shutdown = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var pump = bench.World.PumpCommandsAsync(shutdown.Token);
        try
        {
            var enter = bench.World.TryEnterAsync(reenter.Session, CancellationToken.None);
            await Task.Delay(400);
            Assert.False(enter.IsCompleted);
            gate.Release.Set();
            Assert.True(await enter.WaitAsync(TimeSpan.FromSeconds(12)), reenter.Session.EnterRefusal);
        }
        finally
        {
            gate.Release.Set();
            shutdown.Cancel();
            await pump;
        }
    }

    [Fact]
    public async Task Reenter_waits_for_an_in_flight_economy_reservation_instead_of_refusing()
    {
        var gate = new GatedEconomyStore();
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, accounts: gate.Store, store: gate.Inner);
        bench.World.StartEconomyPersist();
        var player = await bench.EnterAsync(items: [new StoredItem(Adena, 4, -1)]);
        gate.Armed = true;
        _ = bench.World.ExecuteAsync(player.Session, new DestroyItemCommand(player.Slot(Adena), 1), CancellationToken.None);
        bench.World.StepSimulationWithoutEconomyWait();
        Assert.True(gate.Entered.Wait(TimeSpan.FromSeconds(10)));

        bench.World.DriveRegenAffinity();
        using var shutdown = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var pump = bench.World.PumpCommandsAsync(shutdown.Token);
        try
        {
            var reenter = Task.Run(() => bench.World.TryEnterAsync(player.Session, CancellationToken.None));
            await Task.Delay(400);
            Assert.False(reenter.IsCompleted);
            gate.Release.Set();
            Assert.True(await reenter.WaitAsync(TimeSpan.FromSeconds(10)));
            bench.World.RunOnWorldThread(() =>
            {
                Assert.True(bench.World.TryGetLivePlayer(player.Session, out var live));
                Assert.Equal(3, live.Inventory!.CountOf(Adena));
            });
        }
        finally
        {
            gate.Armed = false;
            gate.Release.Set();
            shutdown.Cancel();
            await pump;
            bench.World.StopEconomyPersist();
        }
    }

    [Fact]
    public async Task Superseding_login_while_reenter_barrier_waits_leaves_one_session()
    {
        var delay = new DelayingAccountStore(TimeSpan.FromSeconds(2));
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, accounts: delay.Store, store: delay.Inner);
        bench.World.StartPersistWorkers();
        var player = await bench.EnterAsync(items: [new StoredItem(Adena, 8, -1)]);

        var second = new ZoneSession();
        ZoneHandoffTestKit.BindSessionFromFreshSelect(
            second,
            bench.Store,
            bench.World.SessionOwner,
            player.Ticket.Account,
            player.Ticket.CharacterId,
            bench.Now(),
            bench.World);

        bench.World.DriveRegenAffinity();
        using var shutdown = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var pump = bench.World.PumpCommandsAsync(shutdown.Token);
        try
        {
            delay.Armed = true;
            var reenter = bench.World.TryEnterAsync(player.Session, CancellationToken.None);
            await bench.World.SupersedeAccountSessionAsync(second, second.SessionFence, CancellationToken.None);
            delay.Armed = false;
            _ = await reenter;
            Assert.True(await bench.World.TryEnterAsync(second, CancellationToken.None));
            Assert.False(player.Session.InWorld);
            Assert.True(second.InWorld);
            Assert.False(bench.World.IsSameSessionReenterBarrierPending(player.ObjectId));
        }
        finally
        {
            shutdown.Cancel();
            await pump;
        }
    }

    [Fact]
    public async Task Reenter_chains_behind_a_logout_save_still_in_flight()
    {
        var gate = new GatedEconomyStore();
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, accounts: gate.Store, store: gate.Inner);
        var player = await bench.EnterAsync(items: [new StoredItem(Adena, 20, -1)]);
        bench.World.StartEconomyPersist();
        Task? leave = null;
        try
        {
            leave = HoldLogoutSaveInFlight(bench, gate, player);
            var relog = ZoneHandoffTestKit.NewRelogSession(player, bench.Store.Clock());
            var entering = Task.Run(() => bench.World.TryEnterAsync(relog, CancellationToken.None));
            await Task.Delay(300);
            Assert.False(entering.IsCompleted);

            gate.Release.Set();
            await leave.WaitAsync(TimeSpan.FromSeconds(15));
            Assert.True(await entering.WaitAsync(TimeSpan.FromSeconds(15)), relog.EnterRefusal);
            bench.World.RunOnWorldThread(() =>
            {
                Assert.True(bench.World.TryGetLivePlayer(relog, out var live));
                Assert.Equal(19, live.Inventory!.CountOf(Adena));
            });
        }
        finally
        {
            gate.Release.Set();
            if (leave != null)
                await leave.WaitAsync(TimeSpan.FromSeconds(15));
            bench.World.StopEconomyPersist();
        }
    }

    static Task HoldLogoutSaveInFlight(WorldBench bench, GatedEconomyStore gate, BenchPlayer player)
    {
        _ = bench.World.ExecuteAsync(player.Session, new DestroyItemCommand(player.Slot(Adena), 1), CancellationToken.None);
        bench.World.RunOnWorldThread(() => bench.World.StepSimulationWithoutEconomyWait());
        StepUntilEconomyDurable(bench, player);
        Assert.Equal(19, player.Saved().Single(item => item.ItemId == Adena).Count);

        gate.Armed = true;
        var leave = Task.Run(() => bench.World.LeaveAsync(player.Session, CancellationToken.None));
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!bench.World.IsLogoutSavePending(player.ObjectId) && DateTime.UtcNow < deadline)
            Thread.Sleep(5);
        Assert.True(bench.World.IsLogoutSavePending(player.ObjectId), "the logout save was never registered");
        Assert.True(gate.Entered.Wait(TimeSpan.FromSeconds(10)), "the logout commit never reached the store");
        return leave;
    }

    static void StepUntilEconomyDurable(WorldBench bench, BenchPlayer player)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (DateTime.UtcNow < deadline)
        {
            bench.World.StepSimulation();
            if (!bench.World.IsEconomyInFlight(player.ObjectId)
                && !bench.World.HasDeferredInventory(player.ObjectId)
                && player.Saved().Single(item => item.ItemId == Adena).Count == 19)
                return;
        }

        throw new Xunit.Sdk.XunitException("economy never went durable before logout");
    }

    sealed class DelayingAccountStore
    {
        public volatile bool Armed = true;
        public TimeSpan Delay { get; }
        public MemoryAccountStore Inner { get; } = MemoryAccountStore.InMemory();
        public IAccountStore Store { get; }

        public DelayingAccountStore(TimeSpan delay)
        {
            Delay = delay;
            var proxy = DispatchProxy.Create<IAccountStore, Proxy>()!;
            ((Proxy)(object)proxy).Init(Inner, this);
            Store = proxy;
        }

        class Proxy : DispatchProxy
        {
            DelayingAccountStore _owner = null!;
            IAccountStore _inner = null!;

            public void Init(IAccountStore inner, DelayingAccountStore owner)
            {
                _inner = inner;
                _owner = owner;
            }

            protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            {
                ArgumentNullException.ThrowIfNull(targetMethod);
                if (_owner.Armed && targetMethod.Name == nameof(IAccountStore.CommitEconomy))
                    Thread.Sleep(_owner.Delay);
                try
                {
                    return targetMethod.Invoke(_inner, args);
                }
                catch (TargetInvocationException ex) when (ex.InnerException != null)
                {
                    ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                    return null;
                }
            }
        }
    }

    sealed class FlakyLedgerJournal(int failuresBeforeSuccess) : MemoryLedgerJournal
    {
        int _failuresLeft = failuresBeforeSuccess;
        int _unflushed;

        internal void ArmFailures(int count) => _failuresLeft = count;

        public override void Append(LedgerEntry entry)
        {
            base.Append(entry);
            _unflushed++;
        }

        public override int PendingFlushCount => _unflushed;

        public override void Flush()
        {
            if (_failuresLeft > 0)
            {
                _failuresLeft--;
                throw new InvalidOperationException("injected auditable economy flush failure");
            }

            _unflushed = 0;
        }
    }

    /// <summary>Holds every economy commit after <see cref="Armed"/> until <see cref="Release"/>.</summary>
    sealed class GatedEconomyStore
    {
        public ManualResetEventSlim Entered { get; } = new(false);
        public ManualResetEventSlim Release { get; } = new(false);
        public IAccountStore Store { get; }
        public MemoryAccountStore Inner { get; } = MemoryAccountStore.InMemory();
        public volatile bool Armed;

        public GatedEconomyStore()
        {
            var proxy = DispatchProxy.Create<IAccountStore, Proxy>()!;
            ((Proxy)(object)proxy).Init(Inner, this);
            Store = proxy;
        }

        class Proxy : DispatchProxy
        {
            IAccountStore _inner = null!;
            GatedEconomyStore _owner = null!;

            public void Init(IAccountStore inner, GatedEconomyStore owner)
            {
                _inner = inner;
                _owner = owner;
            }

            protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            {
                ArgumentNullException.ThrowIfNull(targetMethod);
                if (targetMethod.Name == nameof(IAccountStore.CommitEconomy) && _owner.Armed)
                {
                    _owner.Entered.Set();
                    _owner.Release.Wait();
                }
                try
                {
                    return targetMethod.Invoke(_inner, args);
                }
                catch (TargetInvocationException ex) when (ex.InnerException != null)
                {
                    throw ex.InnerException;
                }
            }
        }
    }
}