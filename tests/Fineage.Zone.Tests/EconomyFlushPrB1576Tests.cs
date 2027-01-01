using System.Diagnostics;
using System.Reflection;
using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Economy;
using Fineage.Game.Shops;
using Fineage.Protocol.Telemetry;
using Fineage.Testing;
using Fineage.Zone;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>#1576 PR B: worker-side bag materialization from immutable steal snapshots.</summary>
public class EconomyFlushPrB1576Tests
{
    const int Adena = ShopTrade.AdenaItemId;

    [Fact]
    public void CaptureBagSteal_snapshots_rows_without_populating_commit_bags()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        var session = new ZoneSession();
        session.BindAuth(1, "acct", "Hero", 0, new AccountSessionFence(Guid.NewGuid(), 1));
        var inventory = new PlayerInventory(bench.Game.Items);
        inventory.AddPieces(Adena, 4);
        var stolen = new EconomyPersistBatch();
        stolen.Inventories.Add((1, session, inventory));

        EconomyPersistBagSteal? capture = null;
        bench.World.RunOnWorldThread(() =>
        {
            var method = typeof(ZoneWorld).GetMethod(
                "CaptureBagSteal",
                BindingFlags.Instance | BindingFlags.NonPublic);
            capture = (EconomyPersistBagSteal)method!.Invoke(bench.World, [stolen])!;
        });

        Assert.NotNull(capture);
        Assert.Equal(4, capture!.Inventories[0].Inventory.Single(i => i.ItemId == Adena).Count);
        Assert.Empty(stolen.Bags);
        inventory.AddPieces(Adena, 50);
        var bags = EconomyPersistService.MaterializeEconomyBags(capture);
        Assert.Equal(4, bags.Single().Inventory!.Single(i => i.ItemId == Adena).Count);
        bench.World.StopEconomyPersist();
    }

    [Fact]
    public async Task Worker_records_bags_serialize_subphase_not_simulation_step()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        bench.World.StartEconomyPersist();
        var player = await bench.EnterAsync(items: [new StoredItem(Adena, 2, -1)]);
        Assert.True(bench.World.DrainEconomyPersist());
        using var collector = new MetricsCollector();
        Assert.Null(await bench.World.TryGiveItemAsync(player.Session, Adena, 1, CancellationToken.None));
        Assert.True(bench.World.DrainEconomyPersist());
        Assert.Contains(
            ZoneWorld.PhaseFlushBagsSerialize,
            collector.Snapshot().Stages.Select(s => s.Stage));
        bench.World.StopEconomyPersist();
    }

    [Fact]
    public void MaterializeEconomyBags_reads_only_immutable_steal_not_live_inventory()
    {
        var steal = new EconomyPersistBagSteal();
        var fence = new AccountSessionFence(Guid.NewGuid(), 1);
        steal.Inventories.Add(new EconomyPersistBagSteal.InventoryStealRow(
            42,
            "acct",
            fence,
            [new StoredItem(Adena, 7, -1)]));

        var bags = EconomyPersistService.MaterializeEconomyBags(steal);
        var bag = Assert.Single(bags);
        Assert.Equal(7, bag.Inventory!.Single(i => i.ItemId == Adena).Count);

        steal.Inventories[0] = steal.Inventories[0] with
        {
            Inventory = [new StoredItem(Adena, 99, -1)],
        };
        var again = EconomyPersistService.MaterializeEconomyBags(steal);
        Assert.Equal(99, Assert.Single(again).Inventory!.Single(i => i.ItemId == Adena).Count);
        Assert.Equal(7, bag.Inventory!.Single(i => i.ItemId == Adena).Count);
    }

    [Fact]
    public async Task In_flight_commit_uses_steal_snapshot_when_live_inventory_mutates_before_write()
    {
        var gate = new BlockingAccountStore();
        var bench = new WorldBench(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            accounts: gate.Store,
            store: gate.Inner);
        Assert.Equal(AddAccountStatus.Created, gate.Store.TryAddAccount("loadbot", "hash", "salt", 1, null));
        Assert.Equal(CreateCharacterStatus.Ok, gate.Store.TryAddCharacter(
            "loadbot", "Bot", 0, 0, 0, out var created, [new StoredItem(Adena, 10, -1)]));
        var session = new ZoneSession();
        ZoneHandoffTestKit.BindSessionWithLease(
            session, gate.Store, bench.World.SessionOwner, bench.World, created!.Id, "loadbot", "Bot", 0);
        Assert.True(await bench.World.TryEnterAsync(session, CancellationToken.None));
        Assert.True(bench.World.DrainEconomyPersist());

        bench.World.RunOnWorldThread(() =>
        {
            var staged = new PlayerInventory(bench.Game.Items);
            staged.AddPieces(Adena, 9);
            bench.World.StageDeferredInventory(session, staged);
        });

        var flush = Task.Run(() =>
        {
            Assert.True(bench.World.TryFlushLedger());
            return bench.World.DrainEconomyPersist();
        });
        Assert.True(gate.Entered.Wait(TimeSpan.FromSeconds(10)));

        bench.World.RunOnWorldThread(() =>
        {
            if (bench.World.TryGetLivePlayer(session, out var player))
                player.Inventory!.AddPieces(Adena, 50);
        });

        gate.Release.Set();
        Assert.True(await flush);
        Assert.True(bench.World.DrainEconomyPersist());
        var saved = gate.Inner.FindById("loadbot", created.Id)!.Items!;
        Assert.Equal(9, saved.Single(i => i.ItemId == Adena).Count);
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
        bench.World.StopEconomyPersist();
    }

    [Fact]
    public async Task Shutdown_drain_materializes_bag_steal_before_worker_stops()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        bench.World.StartEconomyPersist();
        var player = await bench.EnterAsync(items: [new StoredItem(Adena, 4, -1)]);
        Assert.True(bench.World.DrainEconomyPersist());
        Assert.Null(await bench.World.TryGiveItemAsync(player.Session, Adena, 2, CancellationToken.None));
        Assert.True(bench.World.TryFlushLedger());
        bench.World.StopEconomyPersist();
        Assert.Equal(6, player.Saved().Single(i => i.ItemId == Adena).Count);
    }

    sealed class BlockingAccountStore
    {
        public ManualResetEventSlim Entered { get; } = new(false);
        public ManualResetEventSlim Release { get; } = new(false);
        public int WorkerThreadId { get; private set; }
        public IAccountStore Store { get; }
        public MemoryAccountStore Inner { get; } = MemoryAccountStore.InMemory();

        /// <summary>Only an armed gate blocks commit; tests disarm it until setup commits finish.</summary>
        public volatile bool Armed = true;

        public BlockingAccountStore()
        {
            var proxy = DispatchProxy.Create<IAccountStore, BlockingProxy>()!;
            ((BlockingProxy)(object)proxy).Init(Inner, this);
            Store = proxy;
        }

        class BlockingProxy : DispatchProxy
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
                if (targetMethod.Name == nameof(IAccountStore.CommitEconomy) && _owner.Armed)
                {
                    _owner.WorkerThreadId = Environment.CurrentManagedThreadId;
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

    sealed class CommitCaptureStore
    {
        public MemoryAccountStore Inner { get; } = MemoryAccountStore.InMemory();
        public IAccountStore Store { get; }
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
                if (targetMethod.Name == nameof(IAccountStore.CommitEconomy) && _owner.SupersedeNextCommit)
                {
                    _owner.SupersedeNextCommit = false;
                    Interlocked.Increment(ref _owner.SupersedeInvocations);
                    throw new EconomyFenceSupersededException(
                        ((IReadOnlyList<EconomyBagWrite>)args![1]!).Select(b => b.CharacterId).ToList());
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