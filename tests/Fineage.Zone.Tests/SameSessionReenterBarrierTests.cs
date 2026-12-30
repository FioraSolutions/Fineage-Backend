using System.Diagnostics;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Fineage.Accounts;
using Fineage.Game.Economy;
using Fineage.Game.Services;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class SameSessionReenterBarrierTests
{
    const int Adena = WarehouseRules.AdenaItemId;

    [Fact]
    public async Task Driven_world_same_session_reenter_flushes_without_sim_step_store_reads()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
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
            var reenter = bench.World.TryEnterAsync(slow.Session, CancellationToken.None);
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
    public async Task Ledger_flush_failure_refuses_reenter_without_loading_stale_bag()
    {
        var journal = new FlakyLedgerJournal(failuresBeforeSuccess: 0);
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, ledgerJournal: journal);
        var player = await bench.EnterAsync(items: [new StoredItem(Adena, 5, -1)]);
        Assert.Equal(5, player.Saved().Sum(row => row.ItemId == Adena ? row.Count : 0));
        player.Inventory.AddPieces(Adena, 3);
        Assert.Equal(8, player.Inventory.CountOf(Adena));
        bench.World.StageDeferredInventory(player.Session, player.Inventory);

        journal.ArmFailures(1);
        bench.World.StartPersistWorkers();
        Assert.False(await bench.World.TryEnterAsync(player.Session, CancellationToken.None));
        Assert.Equal(5, player.Saved().Sum(row => row.ItemId == Adena ? row.Count : 0));
        Assert.Equal(8, player.Inventory.CountOf(Adena));
        Assert.False(player.Session.InWorld);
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
}