using System.Reflection;
using System.Runtime.ExceptionServices;
using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Economy;
using Fineage.Game.Shops;
using Fineage.Login;
using Fineage.Game.Punishment;
using Fineage.Game.Services;
using Fineage.Protocol;
using Fineage.Testing;
using Fineage.Testing.Postgres;
using Fineage.Zone;
using Fineage.Zone.Punishment;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

[Collection(nameof(PostgresZoneIntegrationCollection))]
[Trait("Category", "Integration")]
[Trait("Category", "Postgres")]
public sealed class AccountSessionLeasePostgresBatch53Tests
{
    const int Adena = ShopTrade.AdenaItemId;

    static MemoryAccountStore InnerMirror(PostgresAccountStore store) =>
        (MemoryAccountStore)typeof(PostgresAccountStore)
            .GetField("_inner", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(store)!;

    static void DowngradeInMemoryMirrorGeneration(PostgresAccountStore store, string account, long generation)
    {
        var inner = InnerMirror(store);
        string loginAccount = AccountLoginNames.Require(account);
        var leasesField = typeof(MemoryAccountStore).GetField(
            "_accountSessionLeases",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        object dict = leasesField.GetValue(inner)!;
        object?[] args = [loginAccount, null];
        Assert.True((bool)dict.GetType().GetMethod("TryGetValue")!.Invoke(dict, args)!);
        object row = args[1]!;
        row.GetType().GetProperty(nameof(AccountSessionFence.Generation))!.SetValue(row, generation);
    }

    static long TotalAdenaInDb(PostgresTestSchema db) =>
        db.ScalarLong("SELECT COALESCE(SUM(count), 0) FROM character_items WHERE item_id = @item", ("item", Adena));

    static WorldBench BootBench(PostgresAccountStore pg) =>
        new(
            LoadTestCombatSettings.Disabled,
            store: InnerMirror(pg),
            accounts: pg,
            journal: pg.OpenLedgerJournal());

    static async Task<BenchPlayer> EnterPgAsync(
        WorldBench bench,
        PostgresAccountStore pg,
        string account,
        string hero,
        StoredItem[]? items = null,
        bool createAccount = true)
    {
        if (createAccount)
        {
            Assert.Equal(AddAccountStatus.Created, pg.TryAddAccount(account, "h", "s", 10_000, null));
            Assert.Equal(CreateCharacterStatus.Ok, pg.TryAddCharacter(account, hero, 0, 0, 0, out var created, items));
        }

        var login = new LoginService(
            pg,
            new ZoneTicketStore(pg, bench.World.SessionOwner),
            WorldStatePunishments.Gate(pg),
            LoginServiceDependencies.Create(bench.Now));
        int charId = pg.FindByName(account, hero)!.Id;
        var play = login.Select(account, charId);
        Assert.True(play.Ok && play.Value != null, play.Message);
        var session = new ZoneSession();
        ZoneHandoffTestKit.BindSessionFromHandoff(
            session, pg, bench.World.SessionOwner, play.Value!, bench.Now(), bench.World);
        Assert.True(await bench.World.TryEnterAsync(session, CancellationToken.None));
        Assert.True(bench.World.TryGetLivePlayer(session, out var player));
        return new BenchPlayer(bench.World, InnerMirror(pg), session, player, play.Value!);
    }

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
    public async Task Postgres_memory_outdated_player_stays()
    {
        using var db = PostgresTestSchema.Create();
        string account = "lag" + db.Suffix;
        using var store = db.OpenStore();
        Assert.Equal(AddAccountStatus.Created, store.TryAddAccount(account, "h", "s", 10_000, null));
        Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter(account, "Lag", 0, 0, 0, out var created));
        int charId = created!.Id;
        AccountSessionFence fence = AccountSessionLeaseTestKit.AcquireLease(store, account, charId);
        long liveGeneration = fence.Generation;
        DowngradeInMemoryMirrorGeneration(store, account, liveGeneration - 2);

        using var bench = BootBench(store);
        bench.World.StartPersistWorkers();
        BenchPlayer player = await EnterPgAsync(bench, store, account, "Lag", createAccount: false);
        Assert.Equal(fence.Generation, player.Session.SessionFence.Generation);

        IReadOnlyList<AccountSessionLeaseOnlineSession> refused = store.RefreshAccountSessionLeasesOnline(
        [
            new AccountSessionLeaseOnlineSession(account, charId, fence),
        ]);
        Assert.Empty(refused);
        bench.World.RunOnWorldThread(() =>
        {
            Assert.Equal(0, AccountSessionLeaseWorkerTestsUtil.DrainStolenSessions(bench.World));
            Assert.True(player.Session.InWorld);
        });
        Assert.True(store.TryGetActiveSessionFence(account, charId, out AccountSessionFence mirror));
        Assert.Equal(liveGeneration, mirror.Generation);
    }

    [Fact]
    public void Postgres_200_players_concurrent_refresh_item_saves_and_reconnects()
    {
        using var db = PostgresTestSchema.Create();
        using var store = db.OpenStore();
        var sessions = new List<AccountSessionLeaseOnlineSession>(200);
        for (int i = 0; i < 200; i++)
        {
            string acct = $"pg{i}{db.Suffix}";
            Assert.Equal(AddAccountStatus.Created, store.TryAddAccount(acct, "h", "s", 1, null));
            Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter(acct, acct, 0, 0, 0, out var created));
            AccountSessionFence fence = AccountSessionLeaseTestKit.AcquireLease(store, acct, created!.Id);
            sessions.Add(new AccountSessionLeaseOnlineSession(acct, created.Id, fence));
        }

        using var done = new ManualResetEventSlim(false);
        var refreshTask = Task.Run(() =>
        {
            for (int r = 0; r < 20; r++)
            {
                IReadOnlyList<AccountSessionLeaseOnlineSession> refused = store.RefreshAccountSessionLeasesOnline(sessions);
                Assert.Empty(refused);
            }

            done.Set();
        });

        var economyTask = Task.Run(() =>
        {
            foreach (var s in sessions)
            {
                _ = store.CommitEconomy([], [new EconomyBagWrite(s.Account, s.CharacterId)
                {
                    SessionFence = s.Fence,
                    Inventory = store.FindById(s.Account, s.CharacterId)!.Items,
                }]);
            }

            done.Set();
        });

        Assert.True(Task.WaitAll([refreshTask, economyTask], TimeSpan.FromSeconds(120)));
        Assert.True(done.Wait(TimeSpan.FromMilliseconds(100)));
    }

    [Fact]
    public async Task Postgres_stolen_lease_after_completed_trade_preserves_total_adena()
    {
        using var db = PostgresTestSchema.Create();
        using var store = db.OpenStore();
        long before = TotalAdenaInDb(db);
        using var bench = BootBench(store);
        bench.World.StartPersistWorkers();
        var seller = await EnterPgAsync(
            bench, store, "sell" + db.Suffix, "Sell", [new StoredItem(Adena, 100, -1)]);
        var buyer = await EnterPgAsync(
            bench, store, "buy" + db.Suffix, "Buy", [new StoredItem(Adena, 100, -1)]);
        await TradeAdenaAsync(bench, seller, buyer, 40);
        bench.World.StepSimulationWithoutEconomyWait();

        AccountSessionFence stolen = seller.Session.SessionFence;
        Assert.Equal(
            AccountSessionLeaseAcquireStatus.Acquired,
            store.TryAcquireAccountSessionLease(
                seller.Ticket.Account,
                seller.ObjectId,
                bench.World.SessionOwner,
                Guid.NewGuid(),
                AccountSessionLeaseCaptureMode.HandoffTicket,
                out _));

        AccountSessionLeaseWorkerTestsUtil.InvokeWorkerRefresh(bench.World);
        bench.World.RunOnWorldThread(() =>
        {
            Assert.Equal(1, AccountSessionLeaseWorkerTestsUtil.DrainStolenSessions(bench.World));
            Assert.False(seller.Session.InWorld);
        });
        Assert.True(SpinWait.SpinUntil(() => bench.World.EconomyPersistPending == 0, TimeSpan.FromSeconds(20)));
        Assert.Equal(before, TotalAdenaInDb(db));
    }

    [Fact]
    public async Task Postgres_shutdown_drains_waiting_item_saves_and_releases()
    {
        using var db = PostgresTestSchema.Create();
        var inner = db.OpenStore();
        var gate = BlockingCommitStore.Wrap(inner);
        using var bench = BootBench(inner);
        bench.World.StartPersistWorkers();
        var player = await EnterPgAsync(bench, inner, "shut" + db.Suffix, "Shut", [new StoredItem(Adena, 10, -1)]);
        Assert.Null(await bench.World.TryGiveItemAsync(player.Session, Adena, 3, CancellationToken.None));
        Assert.True(bench.World.DrainEconomyPersist());
        gate.Block.Set();
        gate.CommitEntered.Reset();
        Assert.Null(await bench.World.TryGiveItemAsync(player.Session, Adena, 1, CancellationToken.None));
        Assert.True(bench.World.TryFlushLedger());
        Assert.True(gate.CommitEntered.Wait(TimeSpan.FromSeconds(15)));

        AccountSessionFence fence = player.Session.SessionFence;
        var worker = AccountSessionLeaseWorkerTestsUtil.GetWorker(bench.World);
        Task release = Task.Run(() => worker.ReleaseAndWait(player.Ticket.Account, player.ObjectId, fence, TimeSpan.FromSeconds(30)));
        bench.World.Dispose();
        gate.Release.Set();
        Assert.True(release.Wait(TimeSpan.FromSeconds(30)));
        using var verify = db.OpenStore();
        Assert.Equal(14, verify.FindById(player.Ticket.Account, player.Ticket.CharacterId)!.Items!.Single(i => i.ItemId == Adena).Count);
    }

    sealed class BlockingCommitStore
    {
        public ManualResetEventSlim Block { get; } = new(false);
        public ManualResetEventSlim Release { get; } = new(false);
        public ManualResetEventSlim CommitEntered { get; } = new(false);
        public IAccountStore Store { get; private set; }

        BlockingCommitStore(IAccountStore store) => Store = store;

        public static BlockingCommitStore Wrap(PostgresAccountStore inner)
        {
            var gate = new BlockingCommitStore(inner);
            var proxy = DispatchProxy.Create<IAccountStore, Proxy>()!;
            ((Proxy)(object)proxy).Init(gate, inner);
            gate.Store = proxy;
            return gate;
        }

        class Proxy : DispatchProxy
        {
            BlockingCommitStore _gate = null!;
            IAccountStore _inner = null!;

            public void Init(BlockingCommitStore gate, IAccountStore inner)
            {
                _gate = gate;
                _inner = inner;
            }

            protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            {
                ArgumentNullException.ThrowIfNull(targetMethod);
                if (targetMethod.Name == nameof(IAccountStore.CommitEconomy))
                {
                    _gate.CommitEntered.Set();
                    if (_gate.Block.IsSet)
                        _gate.Release.Wait(TimeSpan.FromSeconds(30));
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
}

static class AccountSessionLeaseWorkerTestsUtil
{
    public static AccountSessionLeaseWorker GetWorker(ZoneWorld world) =>
        (AccountSessionLeaseWorker)typeof(ZoneWorld)
            .GetField("_sessionLeases", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(world)!;

    public static int DrainStolenSessions(ZoneWorld world) => GetWorker(world).DrainStolenSessions(world);

    public static void InvokeWorkerRefresh(ZoneWorld world)
    {
        MethodInfo? refresh = typeof(AccountSessionLeaseWorker).GetMethod(
            "TryRefreshAllOnline",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(refresh);
        refresh.Invoke(GetWorker(world), null);
    }
}