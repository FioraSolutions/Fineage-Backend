using System.Reflection;
using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Economy;
using Fineage.Game.Shops;
using Fineage.Login;
using Fineage.Testing;
using Fineage.Testing.Postgres;
using Fineage.Zone.Security;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

[Collection(nameof(PostgresZoneIntegrationCollection))]
[Trait("Category", "Integration")]
[Trait("Category", "Postgres")]
public sealed class EconomyFlushPrA1576IntegrationTests : IDisposable
{
    const int Adena = ShopTrade.AdenaItemId;
    readonly PostgresTestSchema _db = PostgresTestSchema.Create();

    public void Dispose() => _db.Dispose();

    static long AdenaInDb(PostgresTestSchema db, int characterId) =>
        db.ScalarLong(
            "SELECT COALESCE(SUM(count), 0) FROM character_items WHERE character_id = @id AND item_id = @item",
            ("id", characterId),
            ("item", Adena));

    static long LedgerAdenaHoldings(ZoneWorld world, int characterId) =>
        world.Ledger.HoldingsOf(LedgerAccount.Inventory(characterId)).CountOf(Adena);

    async Task<PostgresPlayer> EnterAsync(PostgresGateStore gate, WorldBench bench, string account, string name, StoredItem[] items)
    {
        Assert.Equal(AddAccountStatus.Created, gate.Inner.TryAddAccount(account, "hash", "salt", 1, null));
        Assert.Equal(CreateCharacterStatus.Ok, gate.Inner.TryAddCharacter(account, name, 0, 0, 0, out var created, items));
        var login = new LoginService(
            gate.Inner,
            new ZoneTicketStore(gate.Inner, bench.World.SessionOwner),
            WorldStatePunishments.Gate(gate.Inner),
            LoginServiceDependencies.Create(bench.Now));
        var play = login.Select(account, created!.Id);
        Assert.True(play.Ok && play.Value != null, play.Message);
        var session = new ZoneSession();
        ZoneHandoffTestKit.BindSessionFromHandoff(
            session, gate.Inner, bench.World.SessionOwner, play.Value!, bench.Now(), bench.World, play.Value!.Race, play.Value.Sex);
        Assert.True(await bench.World.TryEnterAsync(session, CancellationToken.None));
        Assert.True(bench.World.TryGetLivePlayer(session, out var player));
        return new PostgresPlayer(gate, bench, session, player, play.Value!);
    }

    static readonly ZoneAdminPolicy KukAdmin = ZoneTestAdminPolicy.FromGrants(["KuK"]);

    static WorldBench Boot(PostgresGateStore gate, ZoneAdminPolicy? adminPolicy = null)
    {
        ILedgerJournal journal = gate.Inner.OpenLedgerJournal();
        return new WorldBench(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            accounts: gate.Accounts,
            journal: journal,
            adminPolicy: adminPolicy ?? ZoneTestAdminPolicy.DefaultWorldGate);
    }

    [Fact]
    public async Task Zone_stop_while_commit_is_blocked_leaves_postgres_counts_unchanged()
    {
        var gate = new PostgresGateStore(_db.OpenStore());
        using var bench = Boot(gate);
        var player = await EnterAsync(gate, bench, "stop1", "Stop1", [new StoredItem(Adena, 40, -1)]);
        Assert.True(bench.World.DrainEconomyPersist());
        long beforeDb = AdenaInDb(_db, player.CharacterId);
        long beforeLedger = LedgerAdenaHoldings(bench.World, player.CharacterId);

        gate.BlockCommit.Set();
        Assert.Null(await bench.World.TryGiveItemAsync(player.Session, Adena, 3, CancellationToken.None));
        Assert.True(bench.World.TryFlushLedger());
        Assert.True(gate.CommitEntered.Wait(TimeSpan.FromSeconds(15)), "economy worker never reached CommitEconomy");

        Assert.Equal(beforeDb, AdenaInDb(_db, player.CharacterId));
        Assert.Equal(beforeLedger, LedgerAdenaHoldings(bench.World, player.CharacterId));

        gate.BlockCommit.Reset();
        gate.ReleaseCommit.Set();
        Assert.True(bench.World.DrainEconomyPersist());

        Assert.Equal(beforeDb + 3, AdenaInDb(_db, player.CharacterId));
        Assert.Equal(beforeLedger + 3, LedgerAdenaHoldings(bench.World, player.CharacterId));
        bench.World.StopEconomyPersist();
    }

    [Fact]
    public async Task After_postgres_commit_before_publish_reply_keeps_each_item_once()
    {
        var gate = new PostgresGateStore(_db.OpenStore());
        using var bench = Boot(gate, KukAdmin);
        var player = await EnterAsync(gate, bench, "KuK", "Pub1", [new StoredItem(Adena, 50, -1)]);
        Assert.True(bench.World.DrainEconomyPersist());
        long beforeDb = AdenaInDb(_db, player.CharacterId);

        gate.BlockCommit.Set();
        var grant = bench.World.ExecuteAsync(player.Session, new BypassCommand(0, "admin_create_item 57 4"), CancellationToken.None);
        bench.World.StepSimulationWithoutEconomyWait();
        Assert.True(
            bench.World.HasDeferredInventory(player.ObjectId) || bench.World.IsEconomyInFlight(player.ObjectId),
            "step end should steal the dirty bag onto the persist worker queue");
        Assert.Null(await grant);
        Assert.True(gate.CommitEntered.Wait(TimeSpan.FromSeconds(15)), "commit never started");

        gate.HoldAfterCommit.Set();
        var flush = Task.Run(() => bench.World.TryFlushLedger());
        gate.ReleaseCommit.Set();
        Assert.True(gate.AfterCommitEntered.Wait(TimeSpan.FromSeconds(15)), "commit never finished postgres");

        Assert.Equal(beforeDb + 4, AdenaInDb(_db, player.CharacterId));
        Assert.Equal(beforeDb + 4, LedgerAdenaHoldings(bench.World, player.CharacterId));
        Assert.False(flush.IsCompleted, "flush returned before completion drain");

        gate.HoldAfterCommit.Reset();
        gate.AfterCommitRelease.Set();
        Assert.True(await flush.WaitAsync(TimeSpan.FromSeconds(15)));
        Assert.True(bench.World.DrainEconomyPersist());
        Assert.Equal(beforeDb + 4, AdenaInDb(_db, player.CharacterId));
        bench.World.StopEconomyPersist();
    }

    [Fact]
    public async Task Queue_full_then_drain_preserves_postgres_adena_totals()
    {
        string? prior = Environment.GetEnvironmentVariable("FINEAGE_ECONOMY_PERSIST_QUEUE_CAPACITY");
        try
        {
            Environment.SetEnvironmentVariable("FINEAGE_ECONOMY_PERSIST_QUEUE_CAPACITY", "2");
            var gate = new PostgresGateStore(_db.OpenStore());
            using var bench = Boot(gate);

            var a = await EnterAsync(gate, bench, "qa", "QA", [new StoredItem(Adena, 100, -1)]);
            var b = await EnterAsync(gate, bench, "qb", "QB", [new StoredItem(Adena, 100, -1)]);
            var c = await EnterAsync(gate, bench, "qc", "QC", [new StoredItem(Adena, 100, -1)]);
            Assert.True(bench.World.DrainEconomyPersist());

            gate.BlockCommit.Set();
            Assert.Null(await bench.World.TryGiveItemAsync(a.Session, Adena, 1, CancellationToken.None));
            Assert.Null(await bench.World.TryGiveItemAsync(b.Session, Adena, 1, CancellationToken.None));
            Assert.Null(await bench.World.TryGiveItemAsync(c.Session, Adena, 1, CancellationToken.None));

            Assert.True(bench.World.TryFlushLedger());
            Assert.True(gate.CommitEntered.Wait(TimeSpan.FromSeconds(15)));
            Assert.True(bench.World.TryFlushLedger());
            Assert.False(bench.World.TryFlushLedger(), "third flush should hit a full worker queue");

            long expectedDb = AdenaInDb(_db, a.CharacterId) + AdenaInDb(_db, b.CharacterId) + AdenaInDb(_db, c.CharacterId);
            gate.BlockCommit.Reset();
            gate.ReleaseCommit.Set();
            Assert.True(bench.World.DrainEconomyPersist());

            Assert.True(bench.World.TryFlushLedger());
            Assert.True(bench.World.DrainEconomyPersist());

            long afterDb = AdenaInDb(_db, a.CharacterId) + AdenaInDb(_db, b.CharacterId) + AdenaInDb(_db, c.CharacterId);
            Assert.Equal(expectedDb + 3, afterDb);
        }
        finally
        {
            if (prior == null)
                Environment.SetEnvironmentVariable("FINEAGE_ECONOMY_PERSIST_QUEUE_CAPACITY", null);
            else
                Environment.SetEnvironmentVariable("FINEAGE_ECONOMY_PERSIST_QUEUE_CAPACITY", prior);
        }
    }

    [Fact]
    public async Task Superseded_fence_discards_live_bag_and_ends_session_without_postgres_write()
    {
        var gate = new PostgresGateStore(_db.OpenStore());
        using var bench = Boot(gate);
        var player = await EnterAsync(gate, bench, "fence1", "Fence1", [new StoredItem(Adena, 12, -1)]);
        Assert.True(bench.World.DrainEconomyPersist());
        long beforeDb = AdenaInDb(_db, player.CharacterId);

        var destroy = bench.World.ExecuteAsync(
            player.Session, new DestroyItemCommand(player.Slot(Adena), 2), CancellationToken.None);
        bench.World.StepSimulationWithoutEconomyWait();
        Assert.True(
            bench.World.HasDeferredInventory(player.ObjectId) || bench.World.IsEconomyInFlight(player.ObjectId),
            "step end should steal the dirty bag onto the persist worker queue");
        Assert.Null(await destroy);

        Assert.Equal(
            AccountSessionLeaseAcquireStatus.Acquired,
            gate.Inner.TryAcquireAccountSessionLease(
                player.Ticket.Account,
                player.CharacterId,
                bench.World.SessionOwner + "-new",
                Guid.NewGuid(),
                AccountSessionLeaseCaptureMode.Exclusive,
                out _));

        Assert.True(bench.World.TryFlushLedger());
        Assert.True(bench.World.DrainEconomyPersist());

        Assert.Equal(beforeDb, AdenaInDb(_db, player.CharacterId));
        Assert.False(player.Session.InWorld);
        Assert.False(player.Session.HasValidSessionFence);
        Assert.False(bench.World.TryGetLivePlayer(player.Session, out _));
        Assert.False(bench.World.IsEconomyInFlight(player.ObjectId));
    }

    [Fact]
    public async Task Detach_and_reenter_during_same_commands_step_keeps_correct_bag()
    {
        using var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        bench.World.StartPersistWorkers();
        var player = await bench.EnterAsync("re1", "Re1", [new StoredItem(Adena, 20, -1)]);
        Assert.True(bench.World.DrainEconomyPersist());

        bool ran;
        bench.AppliedCommandRelease.Handler = world =>
        {
            Assert.True(world.InventoryPersistDeferDepth > 0);
            Assert.True(world.TryDetachPlayer(player.Session, capturePersist: false, out _, out _));
            ran = true;
        };

        ran = false;
        var destroy = bench.World.ExecuteAsync(player.Session, new DestroyItemCommand(player.Slot(Adena), 5), CancellationToken.None);
        bench.World.StepSimulationWithoutEconomyWait();
        Assert.True(ran, "release hook did not run in the commands step");
        Assert.Null(await destroy);
        Assert.True(bench.World.DrainEconomyPersist());

        var again = await bench.EnterAsync("re1", "Re1");
        Assert.Equal(15, again.Saved().Single(i => i.ItemId == Adena).Count);
        bench.World.StopEconomyPersist();
    }

    sealed record PostgresPlayer(PostgresGateStore Gate, WorldBench Bench, ZoneSession Session, ZoneEntity Player, HandoffTicket Ticket)
    {
        public int CharacterId => Ticket.CharacterId;
        public int ObjectId => Session.ObjectId;
        public int Slot(int itemId) => Player.Inventory!.Items.Single(i => i.ItemId == itemId).ObjectId;
    }

    sealed class PostgresGateStore
    {
        public PostgresAccountStore Inner { get; }
        public IAccountStore Accounts { get; }
        public ManualResetEventSlim BlockCommit { get; } = new(false);
        public ManualResetEventSlim ReleaseCommit { get; } = new(false);
        public ManualResetEventSlim CommitEntered { get; } = new(false);
        public ManualResetEventSlim HoldAfterCommit { get; } = new(false);
        public ManualResetEventSlim AfterCommitEntered { get; } = new(false);
        public ManualResetEventSlim AfterCommitRelease { get; } = new(false);
        public int CommitAttempts;

        public void ResetCommitSignals()
        {
            CommitEntered.Reset();
            AfterCommitEntered.Reset();
        }

        public PostgresGateStore(PostgresAccountStore inner)
        {
            Inner = inner;
            var proxy = DispatchProxy.Create<IAccountStore, Proxy>()!;
            ((Proxy)(object)proxy).Init(this);
            Accounts = proxy;
        }

        class Proxy : DispatchProxy
        {
            PostgresGateStore _owner = null!;
            PostgresAccountStore _inner = null!;

            public void Init(PostgresGateStore owner)
            {
                _owner = owner;
                _inner = owner.Inner;
            }

            protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            {
                ArgumentNullException.ThrowIfNull(targetMethod);
                if (targetMethod.Name == nameof(IAccountStore.CommitEconomy))
                {
                    Interlocked.Increment(ref _owner.CommitAttempts);
                    _owner.CommitEntered.Set();
                    if (_owner.BlockCommit.IsSet)
                        _owner.ReleaseCommit.Wait(TimeSpan.FromSeconds(30));
                    var result = targetMethod.Invoke(_inner, args);
                    if (_owner.HoldAfterCommit.IsSet)
                    {
                        _owner.AfterCommitEntered.Set();
                        _owner.AfterCommitRelease.Wait(TimeSpan.FromSeconds(30));
                    }

                    return result;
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