using System.Diagnostics;
using System.Reflection;
using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Economy;
using Fineage.Game.Shops;
using Fineage.Protocol;
using Fineage.Zone;
using Fineage.Zone.Simulation;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>#1576 PR A: deferred ApplyCommands flush, worker-side lease refresh, fence supersession.</summary>
public sealed class EconomyFlushPrA1576Tests
{
    const int Adena = ShopTrade.AdenaItemId;

    [Fact]
    public async Task Two_players_dirty_in_one_step_commit_in_one_batch()
    {
        var capture = new CommitCaptureStore();
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, accounts: capture.Store, store: capture.Inner);
        bench.World.StartEconomyPersist();
        var a = await bench.EnterAsync(items: [new StoredItem(Adena, 10, -1)]);
        var b = await bench.EnterAsync(items: [new StoredItem(Adena, 10, -1)]);
        Assert.True(bench.World.DrainEconomyPersist());

        var d1 = bench.World.ExecuteAsync(a.Session, new DestroyItemCommand(a.Slot(Adena), 1), CancellationToken.None);
        var d2 = bench.World.ExecuteAsync(b.Session, new DestroyItemCommand(b.Slot(Adena), 1), CancellationToken.None);
        bench.World.StepSimulationWithoutEconomyWait();
        Assert.True(bench.World.DrainEconomyPersist());

        Assert.Equal(1, capture.CommitInvocations);
        Assert.Equal(2, capture.LastBagCount);
        Assert.Null(await d1);
        Assert.Null(await d2);
        Assert.Equal(9, a.Saved().Single(i => i.ItemId == Adena).Count);
        Assert.Equal(9, b.Saved().Single(i => i.ItemId == Adena).Count);
        bench.World.StopEconomyPersist();
    }

    [Fact]
    public async Task Superseded_fence_abandons_batch_without_restoring_superseded_bag()
    {
        var capture = new CommitCaptureStore();
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, accounts: capture.Store, store: capture.Inner);
        bench.World.StartEconomyPersist();
        var player = await bench.EnterAsync(items: [new StoredItem(Adena, 5, -1)]);
        Assert.True(bench.World.DrainEconomyPersist());
        capture.SupersedeNextCommit = true;
        Assert.Null(await bench.World.TryGiveItemAsync(player.Session, Adena, 3, CancellationToken.None));
        Assert.True(bench.World.DrainEconomyPersist());

        Assert.Equal(1, capture.SupersedeInvocations);
        Assert.Equal(5, player.Saved().Sum(i => i.ItemId == Adena ? i.Count : 0));
        Assert.False(bench.World.IsEconomyInFlight(player.ObjectId));
        Assert.False(player.Session.InWorld);
        Assert.False(player.Session.HasValidSessionFence);
        bench.World.StopEconomyPersist();
    }

    [Fact]
    public void ApplyCommands_defer_depth_returns_to_zero_when_command_throws()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        bench.World.StartEconomyPersist();
        var player = bench.EnterAsync(items: [new StoredItem(Adena, 1, -1)]).GetAwaiter().GetResult();
        Assert.True(bench.World.DrainEconomyPersist());

        var task = bench.World.ExecuteAsync(player.Session, new ThrowingTestCommand(), CancellationToken.None);
        bench.World.StepSimulationWithoutEconomyWait();
        Assert.True(task.IsCompleted);
        Assert.True(task.IsFaulted);
        Assert.Equal(0, bench.World.InventoryPersistDeferDepth);
        bench.World.StopEconomyPersist();
    }

    [Fact]
    public async Task Slow_postgres_commit_does_not_block_simulation_step()
    {
        var gate = new SlowCommitStore(3000);
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, accounts: gate.Store, store: gate.Inner);
        bench.World.StartEconomyPersist();
        var player = await bench.EnterAsync(items: [new StoredItem(Adena, 2, -1)]);
        Assert.True(bench.World.DrainEconomyPersist());
        Assert.Null(await bench.World.TryGiveItemAsync(player.Session, Adena, 1, CancellationToken.None));

        var flushTask = Task.Run(() => bench.World.TryFlushLedger());
        Assert.True(gate.Entered.Wait(TimeSpan.FromSeconds(10)));

        var stepSw = Stopwatch.StartNew();
        bench.World.RunOnWorldThread(() => bench.World.StepSimulationWithoutEconomyWait());
        stepSw.Stop();
        Assert.True(stepSw.ElapsedMilliseconds < 500,
            $"simulation step waited on Postgres ({stepSw.ElapsedMilliseconds}ms); budget is {ZoneSimulationSettings.StepMilliseconds}ms");

        gate.Release.Set();
        Assert.True(await flushTask);
        Assert.True(bench.World.DrainEconomyPersist());
        bench.World.StopEconomyPersist();
    }

    [Fact]
    public async Task New_session_lease_prevents_stale_queued_owner_bag_from_committing()
    {
        var capture = new CommitCaptureStore();
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, accounts: capture.Store, store: capture.Inner);
        bench.World.StartEconomyPersist();
        var player = await bench.EnterAsync("stale", "Stale", items: [new StoredItem(Adena, 12, -1)]);
        Assert.True(bench.World.DrainEconomyPersist());
        int commitsBefore = capture.CommitInvocations;

        Guid newSession = Guid.NewGuid();
        var destroy = bench.World.ExecuteAsync(
            player.Session, new DestroyItemCommand(player.Slot(Adena), 2), CancellationToken.None);
        _ = bench.World.ExecuteAsync(
            player.Session, new BumpAccountSessionLeaseCommand(capture.Inner, newSession), CancellationToken.None);
        bench.World.StepSimulationWithoutEconomyWait();

        Assert.True(bench.World.TryFlushLedger());
        Assert.True(SpinWait.SpinUntil(() =>
        {
            bench.World.StepSimulationWithoutEconomyWait();
            bench.World.DrainEconomyPersist();
            return bench.World.EconomyPersistPending == 0;
        }, TimeSpan.FromSeconds(10)));

        Assert.Equal(commitsBefore, capture.CommitInvocations);
        Assert.Equal(12, player.Saved().Sum(i => i.ItemId == Adena ? i.Count : 0));
        Assert.False(player.Session.InWorld);
        Assert.Null(await destroy);
        bench.World.StopEconomyPersist();
    }

    /// <summary>
    /// #1581 reconnect-storm: a step batch captured before evict must offline-commit after handoff bumps the lease,
    /// not abandon as superseded (which dropped durable state and cleared in-flight while a relog waited).
    /// </summary>
    [Fact]
    public async Task Rapid_relog_in_flight_economy_commits_offline_after_lease_handoff()
    {
        var store = MemoryAccountStore.InMemory();
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, accounts: store, store: store);
        bench.World.StartEconomyPersist();
        var player = await bench.EnterAsync("rst", "Rst", items: [new StoredItem(Adena, 50, -1)]);
        Assert.True(bench.World.DrainEconomyPersist());

        var destroy = bench.World.ExecuteAsync(
            player.Session, new DestroyItemCommand(player.Slot(Adena), 1), CancellationToken.None);
        bench.World.StepSimulationWithoutEconomyWait();
        Assert.True(
            bench.World.HasDeferredInventory(player.ObjectId) || bench.World.IsEconomyInFlight(player.ObjectId),
            "step end should steal the dirty bag onto the persist worker queue");

        var leave = bench.World.LeaveAsync(player.Session, CancellationToken.None);
        var logoutRegistered = DateTime.UtcNow.AddSeconds(10);
        while (!bench.World.IsLogoutSavePending(player.ObjectId) && DateTime.UtcNow < logoutRegistered)
        {
            bench.World.StepSimulationWithoutEconomyWait();
            Thread.Sleep(5);
        }

        Assert.True(bench.World.IsLogoutSavePending(player.ObjectId), "logout save was not registered");

        Assert.Equal(
            AccountSessionLeaseAcquireStatus.Acquired,
            store.TryAcquireAccountSessionLease(
                "rst",
                player.ObjectId,
                bench.World.SessionOwner,
                Guid.NewGuid(),
                AccountSessionLeaseCaptureMode.HandoffTicket,
                out _));

        var relog = ZoneHandoffTestKit.NewRelogSession(player, store.Clock());
        var entering = Task.Run(async () => await bench.World.TryEnterAsync(relog, CancellationToken.None));

        Assert.Null(await destroy.WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.True(SpinWait.SpinUntil(
            () =>
            {
                bench.World.StepSimulationWithoutEconomyWait();
                bench.World.DrainEconomyPersist();
                return bench.World.EconomyPersistPending == 0;
            },
            TimeSpan.FromSeconds(15)));

        var enterDeadline = DateTime.UtcNow.AddSeconds(30);
        while (!entering.IsCompleted && DateTime.UtcNow < enterDeadline)
        {
            bench.World.StepSimulationWithoutEconomyWait();
            bench.World.DrainEconomyPersist();
            Thread.Sleep(5);
        }

        await leave.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(entering.IsCompleted, "relog enter did not complete");
        Assert.True(await entering, relog.EnterRefusal);
        Assert.Equal(49, player.Saved().Single(i => i.ItemId == Adena).Count);
        bench.World.RunOnWorldThread(() =>
        {
            Assert.True(bench.World.TryGetLivePlayer(relog, out var live));
            Assert.Equal(49, live.Inventory!.Items.Single(i => i.ItemId == Adena).Count);
        });
        bench.World.StopEconomyPersist();
    }

    static long TotalStoredAdena(MemoryAccountStore store, params int[] characterIds)
    {
        long sum = 0;
        foreach (int id in characterIds)
        {
            var record = store.FindByCharacterId(id);
            if (record?.Items == null)
                continue;
            sum += record.Items.Where(i => i.ItemId == Adena).Sum(i => (long)i.Count);
        }

        return sum;
    }

    static long TotalAdenaInLedger(ZoneWorld world) =>
        world.Ledger.NonEmptyAccounts().Sum(pair => pair.Holdings.CountOf(Adena));

    static async Task TradeAdenaAsync(WorldBench bench, BenchPlayer seller, BenchPlayer buyer, int count)
    {
        var offered = seller.Player.Inventory!.Items.Single(i => i.ItemId == Adena);
        Assert.Null(await bench.World.TryTradeRequestAsync(
            seller.Session, new TradeRequestMsg { TargetObjectId = buyer.Player.ObjectId }, CancellationToken.None));
        Assert.Null(await bench.World.TryTradeAnswerAsync(
            buyer.Session,
            new TradeAnswerRequestMsg { RequestorObjectId = seller.Player.ObjectId, Response = 1 },
            CancellationToken.None));
        Assert.Null(await bench.World.TryTradeAddItemAsync(
            seller.Session,
            new TradeAddItemRequestMsg { InventoryObjectId = offered.ObjectId, Count = count },
            CancellationToken.None));
        Assert.Null(await bench.World.TryTradeDoneAsync(
            seller.Session, new TradeDoneRequestMsg { Response = 1 }, CancellationToken.None));
    }

    [Fact]
    public async Task Trade_then_immediate_reconnect_keeps_total_adena_and_ledger()
    {
        var store = MemoryAccountStore.InMemory();
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, accounts: store, store: store);
        bench.World.StartEconomyPersist();
        var a = await bench.EnterAsync("trad", "TradA", items: [new StoredItem(Adena, 100, -1)]);
        var b = await bench.EnterAsync("trdb", "TradB", items: [new StoredItem(Adena, 100, -1)]);
        Assert.True(bench.World.DrainEconomyPersist());
        long total = TotalAdenaInLedger(bench.World);

        await TradeAdenaAsync(bench, a, b, 25);
        bench.World.StepSimulationWithoutEconomyWait();
        Assert.Equal(
            AccountSessionLeaseAcquireStatus.Acquired,
            store.TryAcquireAccountSessionLease(
                "trad",
                a.ObjectId,
                bench.World.SessionOwner,
                Guid.NewGuid(),
                AccountSessionLeaseCaptureMode.HandoffTicket,
                out _));
        Assert.True(SpinWait.SpinUntil(() => bench.World.EconomyPersistPending == 0, TimeSpan.FromSeconds(10)));

        Assert.Equal(total, TotalAdenaInLedger(bench.World));
        bench.World.RunOnWorldThread(() =>
        {
            Assert.True(bench.World.FlushEconomyForReconcile(TimeSpan.FromSeconds(10)));
            bench.World.ReconcileEconomy("trade-reconnect").ThrowIfViolations();
        });
        bench.World.StopEconomyPersist();
    }

    [Fact]
    public async Task Drop_then_immediate_reconnect_keeps_total_adena_and_ledger()
    {
        var store = MemoryAccountStore.InMemory();
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, accounts: store, store: store);
        bench.World.StartEconomyPersist();
        var a = await bench.EnterAsync("drpa", "DrpA", items: [new StoredItem(Adena, 50, -1)]);
        Assert.True(bench.World.DrainEconomyPersist());
        long total = TotalStoredAdena(store, a.ObjectId);

        _ = bench.World.ExecuteAsync(
            a.Session, new DropItemCommand(a.Slot(Adena), 7, 10, 0, 0), CancellationToken.None);
        bench.World.StepSimulationWithoutEconomyWait();
        Assert.Equal(
            AccountSessionLeaseAcquireStatus.Acquired,
            store.TryAcquireAccountSessionLease(
                "drpa",
                a.ObjectId,
                bench.World.SessionOwner,
                Guid.NewGuid(),
                AccountSessionLeaseCaptureMode.HandoffTicket,
                out _));
        Assert.True(SpinWait.SpinUntil(() => bench.World.EconomyPersistPending == 0, TimeSpan.FromSeconds(10)));

        Assert.Equal(total, TotalStoredAdena(store, a.ObjectId));
        bench.World.StopEconomyPersist();
    }

    [Fact]
    public async Task Batch_behind_superseded_one_does_not_write_superseded_rows()
    {
        var rig = new EconomyReconcileTests.Rig();
        var first = rig.Boot();
        first.World.StartEconomyPersist();
        var a = await first.EnterAsync("spsa", "SpsA", items: [new StoredItem(Adena, 100, -1)], x: 0, y: 0, z: 0);
        var b = await first.EnterAsync("spsb", "SpsB", items: [new StoredItem(Adena, 100, -1)], x: 10, y: 0, z: 0);
        var c = await first.EnterAsync("spsc", "SpsC", items: [new StoredItem(Adena, 100, -1)], x: 20, y: 0, z: 0);
        EconomyReconcileTests.Reconciled(first, "start");

        // C's commit blocks inside the gate first; A+B queue behind it — same ordering as the failed-batch durability test.
        rig.Store.Gate = new ManualResetEventSlim(false);
        _ = first.World.ExecuteAsync(c.Session, new DropItemCommand(c.Slot(Adena), 3, 20, 0, 0), CancellationToken.None);
        first.World.StepSimulationWithoutEconomyWait();
        Assert.True(rig.Store.Entered.Wait(TimeSpan.FromSeconds(10)));
        _ = first.World.ExecuteAsync(a.Session, new DropItemCommand(a.Slot(Adena), 4, 0, 0, 0), CancellationToken.None);
        _ = first.World.ExecuteAsync(b.Session, new DropItemCommand(b.Slot(Adena), 6, 10, 0, 0), CancellationToken.None);
        first.World.StepSimulationWithoutEconomyWait();

        Assert.Equal(
            AccountSessionLeaseAcquireStatus.Acquired,
            rig.Store.Inner.TryAcquireAccountSessionLease(
                "spsa",
                a.ObjectId,
                first.World.SessionOwner,
                Guid.NewGuid(),
                AccountSessionLeaseCaptureMode.HandoffTicket,
                out _));

        var gate = rig.Store.Gate;
        rig.Store.Gate = null;
        gate.Set();
        Assert.True(SpinWait.SpinUntil(
            () =>
            {
                first.World.StepSimulationWithoutEconomyWait();
                first.World.DrainEconomyPersist();
                return first.World.EconomyPersistPending == 0;
            },
            TimeSpan.FromSeconds(15)));

        var drops = rig.Durable.Where(e => e.Transaction.Kind == LedgerTxKind.Drop).Select(e => e.Transaction.CausedBy).ToList();
        Assert.Equal([c.ObjectId], drops);
        Assert.Equal(100, rig.Store.Inner.FindByCharacterId(a.ObjectId)!.Items!.Single(i => i.ItemId == Adena).Count);
        Assert.Equal(100, rig.Store.Inner.FindByCharacterId(b.ObjectId)!.Items!.Single(i => i.ItemId == Adena).Count);
        Assert.Equal(97, rig.Store.Inner.FindByCharacterId(c.ObjectId)!.Items!.Single(i => i.ItemId == Adena).Count);
        first.World.StopEconomyPersist();
    }

    [Fact]
    public async Task Old_character_snapshot_while_lease_active_is_rejected_without_changing_stored_adena()
    {
        var store = MemoryAccountStore.InMemory();
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, accounts: store, store: store);
        bench.World.StartEconomyPersist();
        var player = await bench.EnterAsync("snap", "Snap", items: [new StoredItem(Adena, 20, -1)]);
        Assert.True(bench.World.DrainEconomyPersist());
        AccountSessionFence firstFence = player.Session.SessionFence;
        long total = TotalStoredAdena(store, player.ObjectId);

        Assert.Equal(
            AccountSessionLeaseAcquireStatus.Acquired,
            store.TryAcquireAccountSessionLease(
                "snap",
                player.ObjectId,
                bench.World.SessionOwner,
                Guid.NewGuid(),
                AccountSessionLeaseCaptureMode.HandoffTicket,
                out _));

        Assert.False(store.TrySaveVitals("snap", player.ObjectId, firstFence, 10, 10, 10));
        Assert.Equal(total, TotalStoredAdena(store, player.ObjectId));
        bench.World.StopEconomyPersist();
    }

    [Fact]
    public async Task Loadtest_combat_profile_does_not_dirty_inventory_when_already_satisfied()
    {
        var loadTest = new LoadTestCombatSettings(enabled: true, teleportEnabled: false, accountPrefix: "loadbot");
        var bench = new WorldBench(loadTestCombat: loadTest);
        bench.World.StartEconomyPersist();
        var player = await bench.EnterAsync(account: "loadbot1", name: "Loadbot1");
        Assert.True(bench.World.DrainEconomyPersist());

        bench.World.TryApplyLoadTestCombatProfile(player.Player);
        Assert.False(bench.World.HasDirtyEconomy());
        bench.World.StopEconomyPersist();
    }

    sealed class CommitCaptureStore
    {
        public MemoryAccountStore Inner { get; } = MemoryAccountStore.InMemory();
        public IAccountStore Store { get; }
        public int CommitInvocations;
        public int LastBagCount;
        public int SupersedeInvocations;
        public volatile bool SupersedeNextCommit;

        public CommitCaptureStore()
        {
            var proxy = DispatchProxy.Create<IAccountStore, Proxy>()!;
            ((Proxy)(object)proxy).Init(Inner, this);
            Store = proxy;
        }

        class Proxy : DispatchProxy
        {
            CommitCaptureStore _owner = null!;
            IAccountStore _inner = null!;

            public void Init(IAccountStore inner, CommitCaptureStore owner)
            {
                _inner = inner;
                _owner = owner;
            }

            protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            {
                ArgumentNullException.ThrowIfNull(targetMethod);
                if (targetMethod.Name == nameof(IAccountStore.CommitEconomy))
                {
                    if (_owner.SupersedeNextCommit)
                    {
                        _owner.SupersedeNextCommit = false;
                        Interlocked.Increment(ref _owner.SupersedeInvocations);
                        throw new EconomyFenceSupersededException(
                            ((IReadOnlyList<EconomyBagWrite>)args![1]!).Select(b => b.CharacterId).ToList());
                    }

                    _owner.LastBagCount = ((IReadOnlyList<EconomyBagWrite>)args![1]!).Count;
                    try
                    {
                        object? result = targetMethod.Invoke(_inner, args);
                        Interlocked.Increment(ref _owner.CommitInvocations);
                        return result;
                    }
                    catch (TargetInvocationException ex) when (ex.InnerException != null)
                    {
                        throw ex.InnerException;
                    }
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

    sealed class SlowCommitStore
    {
        readonly int _delayMs;

        public ManualResetEventSlim Entered { get; } = new(false);
        public ManualResetEventSlim Release { get; } = new(false);
        public MemoryAccountStore Inner { get; } = MemoryAccountStore.InMemory();
        public IAccountStore Store { get; }

        public SlowCommitStore(int delayMs)
        {
            _delayMs = delayMs;
            var proxy = DispatchProxy.Create<IAccountStore, Proxy>()!;
            ((Proxy)(object)proxy).Init(Inner, this);
            Store = proxy;
        }

        class Proxy : DispatchProxy
        {
            SlowCommitStore _owner = null!;
            IAccountStore _inner = null!;

            public void Init(IAccountStore inner, SlowCommitStore owner)
            {
                _inner = inner;
                _owner = owner;
            }

            protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            {
                ArgumentNullException.ThrowIfNull(targetMethod);
                if (targetMethod.Name == nameof(IAccountStore.CommitEconomy))
                {
                    _owner.Entered.Set();
                    _owner.Release.Wait();
                    if (_owner._delayMs > 0)
                        Thread.Sleep(_owner._delayMs);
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

    sealed class BlockingAccountStore
    {
        public ManualResetEventSlim Entered { get; } = new(false);
        public ManualResetEventSlim Release { get; } = new(false);
        public MemoryAccountStore Inner { get; } = MemoryAccountStore.InMemory();
        public IAccountStore Store { get; }
        public volatile bool Armed = true;
        int _commitEconomyCalls;
        public int CommitEconomyCalls => Volatile.Read(ref _commitEconomyCalls);

        public BlockingAccountStore()
        {
            var proxy = DispatchProxy.Create<IAccountStore, Proxy>()!;
            ((Proxy)(object)proxy).Init(Inner, this);
            Store = proxy;
        }

        class Proxy : DispatchProxy
        {
            BlockingAccountStore _owner = null!;
            IAccountStore _inner = null!;

            public void Init(IAccountStore inner, BlockingAccountStore owner)
            {
                _inner = inner;
                _owner = owner;
            }

            protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            {
                ArgumentNullException.ThrowIfNull(targetMethod);
                if (targetMethod.Name == nameof(IAccountStore.CommitEconomy))
                {
                    if (_owner.Armed)
                    {
                        _owner.Entered.Set();
                        _owner.Release.Wait();
                    }
                }

                try
                {
                    object? result = targetMethod.Invoke(_inner, args);
                    if (targetMethod.Name == nameof(IAccountStore.CommitEconomy))
                        Interlocked.Increment(ref _owner._commitEconomyCalls);
                    return result;
                }
                catch (TargetInvocationException ex) when (ex.InnerException != null)
                {
                    throw ex.InnerException;
                }
            }
        }
    }

    sealed record ThrowingTestCommand : ZoneCommand
    {
        internal override bool Logged => false;

        internal override string? Apply(ZoneWorld world, ZoneSession session, TickContext tick) =>
            throw new InvalidOperationException("injected command failure");
    }

    /// <summary>Bumps the account lease on the simulation thread before the step's economy flush enqueues.</summary>
    sealed record BumpAccountSessionLeaseCommand(MemoryAccountStore Store, Guid NewSession) : ZoneCommand
    {
        internal override bool Logged => false;

        internal override string? Apply(ZoneWorld world, ZoneSession session, TickContext tick)
        {
            Assert.Equal(
                AccountSessionLeaseAcquireStatus.Acquired,
                Store.TryAcquireAccountSessionLease(
                    session.Account,
                    session.ObjectId,
                    world.SessionOwner,
                    NewSession,
                    AccountSessionLeaseCaptureMode.HandoffTicket,
                    out _));
            return null;
        }
    }
}