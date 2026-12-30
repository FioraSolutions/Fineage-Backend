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
        var gate = new BlockingAccountStore();
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, accounts: gate.Store, store: gate.Inner);
        bench.World.StartEconomyPersist();
        var player = await bench.EnterAsync("stale", "Stale", items: [new StoredItem(Adena, 12, -1)]);
        Assert.True(bench.World.DrainEconomyPersist());
        int commitsBefore = gate.CommitEconomyCalls;

        var destroy = bench.World.ExecuteAsync(
            player.Session, new DestroyItemCommand(player.Slot(Adena), 2), CancellationToken.None);
        bench.World.StepSimulationWithoutEconomyWait();

        Assert.Equal(
            AccountSessionLeaseAcquireStatus.Acquired,
            gate.Inner.TryAcquireAccountSessionLease(
                "stale",
                player.ObjectId,
                bench.World.SessionOwner,
                Guid.NewGuid(),
                AccountSessionLeaseCaptureMode.HandoffTicket,
                out _));

        Assert.True(bench.World.TryFlushLedger());
        Assert.True(bench.World.DrainEconomyPersist());

        Assert.Equal(commitsBefore, gate.CommitEconomyCalls);
        Assert.Equal(12, player.Saved().Sum(i => i.ItemId == Adena ? i.Count : 0));
        Assert.False(player.Session.InWorld);
        Assert.Null(await destroy);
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

                    Interlocked.Increment(ref _owner.CommitInvocations);
                    _owner.LastBagCount = ((IReadOnlyList<EconomyBagWrite>)args![1]!).Count;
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
                    Interlocked.Increment(ref _owner._commitEconomyCalls);
                    if (_owner.Armed)
                    {
                        _owner.Entered.Set();
                        _owner.Release.Wait();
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

    sealed record ThrowingTestCommand : ZoneCommand
    {
        internal override bool Logged => false;

        internal override string? Apply(ZoneWorld world, ZoneSession session, TickContext tick) =>
            throw new InvalidOperationException("injected command failure");
    }
}