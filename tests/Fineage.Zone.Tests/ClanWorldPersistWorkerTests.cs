using System.Diagnostics;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Fineage.Accounts;
using Fineage.Accounts.Persistence;
using Fineage.Game.Economy;
using Fineage.Login;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class ClanWorldPersistWorkerTests
{
    [Fact]
    public void Cross_kind_fifo_preserves_enqueue_order()
    {
        var store = MemoryAccountStore.InMemory();
        var order = OrderTrackingStore.Wrap(store);
        var worker = new ClanWorldPersistWorker(order.Proxy);
        var lane = new ZoneClanWorldPersist(worker);
        worker.Start();
        worker.Pause();

        lane.EnqueueManor([], []);
        lane.EnqueueSiege([], [], new Dictionary<int, int>());
        lane.EnqueueChSiege([]);

        Assert.Equal(3, worker.PendingCount);
        Assert.Empty(order.Writes);

        worker.Resume();
        Assert.True(worker.Drain(TimeSpan.FromSeconds(5)));
        worker.Stop();

        Assert.Equal(["SaveManor", "SaveSiege", "SaveSiegableClanHalls"], order.Writes);
        Assert.NotEqual(Environment.CurrentManagedThreadId, worker.LastWriterThreadId);
    }

    [Fact]
    public void Consecutive_same_kind_coalesces_but_not_across_other_kinds()
    {
        var store = MemoryAccountStore.InMemory();
        var order = OrderTrackingStore.Wrap(store);
        var worker = new ClanWorldPersistWorker(order.Proxy);
        var lane = new ZoneClanWorldPersist(worker);
        worker.Start();
        worker.Pause();

        lane.EnqueueManor([ManorRow(1, 10)], []);
        lane.EnqueueManor([ManorRow(1, 99)], []);
        lane.EnqueueSiege([], [], new Dictionary<int, int>());
        lane.EnqueueManor([ManorRow(1, 99), ManorRow(2, 5)], []);

        Assert.Equal(3, worker.PendingCount);

        worker.Resume();
        Assert.True(worker.Drain(TimeSpan.FromSeconds(5)));
        worker.Stop();

        Assert.Equal(2, order.ManorWrites);
        Assert.Single(order.Writes, name => name == "SaveSiege");
        Assert.Equal(99, store.ListManorProduction().Single(p => p.CastleId == 1).Price);
        Assert.Equal(5, store.ListManorProduction().Single(p => p.CastleId == 2).Price);
    }

    [Fact]
    public void Consecutive_clan_rows_coalesce_per_clan_id()
    {
        var store = MemoryAccountStore.InMemory();
        Assert.Equal(AddAccountStatus.Created, store.TryAddAccount("a", "hash", "salt", 1, null));
        var tracking = OrderTrackingStore.Wrap(store);
        var worker = new ClanWorldPersistWorker(tracking.Proxy);
        var lane = new ZoneClanWorldPersist(worker);
        worker.Start();
        worker.Pause();
        Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter("a", "A", HumanClasses.Fighter, 0, 0, out var leader));
        var inserted = store.InsertClan(
            new ClanRecord(0, "Guild", 3, leader!.Id, 0, 0, 0,
                [new ClanMemberRecord(leader.Id, "a", "A", HumanClasses.Fighter, 40, 0)]),
            new CharacterClanState("a", leader.Id, 0, 0, 0));
        Assert.NotNull(inserted);
        var roster = new CharacterClanState("a", leader.Id, inserted!.Id, 0, 0);

        lane.EnqueueClan(inserted with { Level = 5 }, [roster]);
        lane.EnqueueClan(inserted with { Level = 6 }, [roster]);
        lane.EnqueueClan(inserted with { Level = 8, CrestId = 99 }, [roster]);

        Assert.Equal(1, worker.PendingCount);
        Assert.Empty(tracking.Writes);

        worker.Resume();
        worker.Stop();

        Assert.Single(tracking.Writes, name => name == "UpdateClan");
        var saved = store.FindClan(inserted!.Id)!;
        Assert.Equal(8, saved.Level);
        Assert.Equal(99, saved.CrestId);
    }

    [Fact]
    public void Failed_write_retries_with_backoff_then_lands_latest_snapshot()
    {
        var store = MemoryAccountStore.InMemory();
        var flaky = FlakyManorStore.Wrap(store, failures: 2);
        var errors = new List<string>();
        var worker = new ClanWorldPersistWorker(flaky.Proxy, error: errors.Add);
        var lane = new ZoneClanWorldPersist(worker);
        worker.Start();

        lane.EnqueueManor([ManorRow(1, 11)], []);
        lane.EnqueueManor([ManorRow(1, 77)], []);

        Assert.True(worker.Drain(TimeSpan.FromSeconds(10)));
        worker.Stop();

        Assert.Equal(77, store.ListManorProduction().Single().Price);
        Assert.Contains(errors, line => line.Contains("SaveManor", StringComparison.Ordinal) && line.Contains("attempt=1", StringComparison.Ordinal));
    }

    [Fact]
    public void Request_flush_drains_on_worker_thread_within_shutdown_budget()
    {
        var store = MemoryAccountStore.InMemory();
        var worker = new ClanWorldPersistWorker(store);
        var lane = new ZoneClanWorldPersist(worker);
        worker.Start();
        worker.Pause();
        lane.EnqueueManor([ManorRow(3, 42)], []);
        var flush = worker.RequestFlush();
        worker.Resume();
        Assert.True(worker.WaitFlush(flush, ClanWorldPersistWorker.ShutdownFlushBudget));
        worker.Stop();
        Assert.Equal(42, store.ListManorProduction().Single().Price);
    }

    [Fact]
    public void Hot_postgres_paths_do_not_run_under_simulation_marker_when_worker_is_running()
    {
        var store = MemoryAccountStore.InMemory();
        var worker = new ClanWorldPersistWorker(store);
        var lane = new ZoneClanWorldPersist(worker);
        worker.Start();

        var seenOnSim = 0;
        var previous = AccountsSimulationThreadGuard.OnPostgresAccessWhileSimulationActive;
        try
        {
            AccountsSimulationThreadGuard.OnPostgresAccessWhileSimulationActive = _ => seenOnSim++;
            SimulationThreadMarker.Enter();
            lane.EnqueueManor([ManorRow(1, 1)], []);
            lane.EnqueueSiege([], [], new Dictionary<int, int>());
            lane.EnqueueChSiege([]);
            Assert.True(worker.Drain(TimeSpan.FromSeconds(5)));
        }
        finally
        {
            SimulationThreadMarker.Exit();
            AccountsSimulationThreadGuard.OnPostgresAccessWhileSimulationActive = previous;
            worker.Stop();
        }

        Assert.Equal(0, seenOnSim);
    }

    static ManorProductionSave ManorRow(int castleId, int price) =>
        new(castleId, SeedId: 1, Amount: 1, StartAmount: 1, Price: price, NextPeriod: false);

    class OrderTrackingStore : DispatchProxy
    {
        public List<string> Writes { get; } = [];
        public int ManorWrites => Writes.Count(static n => n == "SaveManor");
        public IAccountStore Proxy { get; private set; } = null!;
        IAccountStore _inner = null!;

        public static OrderTrackingStore Wrap(IAccountStore inner)
        {
            var proxy = DispatchProxy.Create<IAccountStore, OrderTrackingStore>()!;
            var tracking = (OrderTrackingStore)(object)proxy;
            tracking._inner = inner;
            tracking.Proxy = proxy;
            return tracking;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            ArgumentNullException.ThrowIfNull(targetMethod);
            if (targetMethod.Name is "SaveManor" or "SaveSiege" or "SaveSiegableClanHalls" or "UpdateClan")
                Writes.Add(targetMethod.Name);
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

    class FlakyManorStore : DispatchProxy
    {
        public int FailuresLeft { get; set; }
        public IAccountStore Proxy { get; private set; } = null!;
        IAccountStore _inner = null!;

        public static FlakyManorStore Wrap(IAccountStore inner, int failures)
        {
            var proxy = DispatchProxy.Create<IAccountStore, FlakyManorStore>()!;
            var flaky = (FlakyManorStore)(object)proxy;
            flaky._inner = inner;
            flaky.FailuresLeft = failures;
            flaky.Proxy = proxy;
            return flaky;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            ArgumentNullException.ThrowIfNull(targetMethod);
            if (targetMethod.Name == nameof(IAccountStore.SaveManor) && FailuresLeft > 0)
            {
                FailuresLeft--;
                return false;
            }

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