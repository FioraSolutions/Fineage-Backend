using System.Diagnostics;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Fineage.Accounts;
using Fineage.Accounts.Persistence;
using Fineage.Game;
using Fineage.Game.Economy;
using Fineage.Game.Services;
using Fineage.Login;
using Fineage.Testing.Postgres;
using Fineage.Zone;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

[Trait("Category", "Integration")]
[Trait("Category", "Postgres")]
[Collection(nameof(PostgresZoneIntegrationCollection))]
public sealed class PostgresSameSessionReenterTests
{
    const int Adena = WarehouseRules.AdenaItemId;
    const int WolfCollar = 2375;
    const int CollarOid = 910_001;

    [Fact]
    public async Task Pickup_then_immediate_reenter_persists_item_exactly_once()
    {
        await using var env = await PostgresReenterEnv.CreateAsync();
        Assert.Null(await env.World.TryGiveItemAsync(env.Session, Adena, 7, CancellationToken.None));
        Assert.True(await env.ReenterWithPumpAsync(shouldSucceed: true));
        env.World.RunOnWorldThread(() =>
        {
            Assert.True(env.World.TryGetLivePlayer(env.Session, out var live));
            Assert.Equal(17, live.Inventory!.CountOf(Adena));
        });

        using var store = env.Db.OpenStore();
        var rows = store.FindById(env.Account, env.CharacterId)!.Items!;
        Assert.Equal(17, rows.Where(i => i.ItemId == Adena).Sum(i => i.Count));
        Assert.Single(rows, i => i.ItemId == Adena);
    }

    [Fact]
    public async Task Failed_persist_refuses_reenter_and_keeps_prior_bag()
    {
        var journal = new FlakyLedgerJournal(0);
        await using var env = await PostgresReenterEnv.CreateAsync(journal: journal);
        env.World.RunOnWorldThread(() =>
        {
            Assert.True(env.World.TryGetLivePlayer(env.Session, out var live));
            live.Inventory!.AddPieces(Adena, 4);
            Assert.Equal(14, live.Inventory.CountOf(Adena));
            env.World.StageDeferredInventory(env.Session, live.Inventory);
        });
        journal.ArmFailures(1);
        // Same flow as SameSessionReenterBarrierTests.Ledger_flush_failure_*: undriven world, no command pump.
        // DrainEconomyPersist + PumpCommandsAsync races an extra economy flush against the single armed journal
        // failure, so the re-enter barrier flush can succeed spuriously (TryEnter true).
        Assert.False(await env.World.TryEnterAsync(env.Session, CancellationToken.None));
        using (var store = env.Db.OpenStore())
            Assert.Equal(10, store.FindById(env.Account, env.CharacterId)!.Items!.Single(i => i.ItemId == Adena).Count);
        Assert.False(env.Session.InWorld);
        Assert.True(env.World.HasDeferredInventory(env.CharacterId));

        Assert.True(await env.World.TryEnterAsync(env.Session, CancellationToken.None), env.Session.EnterRefusal);
        env.World.RunOnWorldThread(() =>
        {
            Assert.True(env.World.TryGetLivePlayer(env.Session, out var live));
            Assert.Equal(14, live.Inventory!.CountOf(Adena));
        });
        using (var store = env.Db.OpenStore())
        {
            var rows = store.FindById(env.Account, env.CharacterId)!.Items!;
            Assert.Equal(14, rows.Where(i => i.ItemId == Adena).Sum(i => i.Count));
            Assert.Single(rows, i => i.ItemId == Adena);
        }
    }

    [Fact]
    public async Task Slow_postgres_persist_during_reenter_does_not_block_other_players()
    {
        await using var env = await PostgresReenterEnv.CreateAsync(slowCommit: TimeSpan.FromSeconds(3));
        var fast = await env.AddAndEnterSecondAsync("fast", "Fast");
        Assert.Null(await env.World.TryGiveItemAsync(env.Session, Adena, 1, CancellationToken.None));

        env.World.DriveRegenAffinity();
        using var shutdown = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var pump = Task.Run(() => env.World.PumpCommandsAsync(shutdown.Token), CancellationToken.None);
        try
        {
            env.DelayStore!.Armed = true;
            var reenter = env.World.TryEnterAsync(env.Session, CancellationToken.None);
            long worstStepMs = 0;
            while (!reenter.IsCompleted && !shutdown.IsCancellationRequested)
            {
                long t0 = Stopwatch.GetTimestamp();
                env.World.RunOnWorldThread(() => { });
                worstStepMs = Math.Max(worstStepMs, (long)Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
                int destX = env.World.RunOnWorldThread(() =>
                {
                    Assert.True(env.World.TryGetLivePlayer(fast.Session, out var live));
                    return live.X + 10;
                });
                await env.World.ExecuteAsync(
                    fast.Session,
                    new MoveCommand(destX, fast.Session.Y, fast.Session.Z),
                    shutdown.Token);
            }

            Assert.True(await reenter.WaitAsync(TimeSpan.FromSeconds(15)));
            Assert.True(worstStepMs < 500, $"other players blocked {worstStepMs}ms on a step during slow re-enter");
        }
        finally
        {
            env.DelayStore!.Armed = false;
            shutdown.Cancel();
            await pump;
        }
    }

    [Fact]
    public async Task Same_session_reenter_does_not_read_postgres_on_simulation_thread()
    {
        await using var env = await PostgresReenterEnv.CreateAsync(forbidSyncAccountStoreOnSimulationThread: true);
        Assert.Null(await env.World.TryGiveItemAsync(env.Session, Adena, 3, CancellationToken.None));
        Assert.True(env.World.DrainEconomyPersist());

        int postgresOnSim = 0;
        var previous = AccountsSimulationThreadGuard.OnPostgresAccessWhileSimulationActive;
        try
        {
            AccountsSimulationThreadGuard.OnPostgresAccessWhileSimulationActive = _ => postgresOnSim++;
            Assert.True(await env.ReenterWithPumpAsync(shouldSucceed: true));
        }
        finally
        {
            AccountsSimulationThreadGuard.OnPostgresAccessWhileSimulationActive = previous;
        }

        Assert.Equal(0, postgresOnSim);
    }

    [Fact]
    public async Task Pet_with_items_out_survives_same_session_reenter()
    {
        await using var env = await PostgresReenterEnv.CreateAsync(
            starter: [new StoredItem(WolfCollar, 1, -1, 0, CollarOid)]);
        Assert.True(env.World.TryGetLivePlayer(env.Session, out var player));
        player.CastingUntilMs = 0;
        player.CombatUntilUnixMs = 0;
        int collarOid = player.Inventory!.Items.Single(i => i.ItemId == WolfCollar).ObjectId;
        Assert.Null(await env.World.TryUseItemAsync(env.Session, collarOid, CancellationToken.None));
        var summon = env.World.RunOnWorldThread(() =>
        {
            env.World.ResolvePendingHitNow(player);
            return env.World.SummonOfOnStep(player);
        });
        Assert.NotNull(summon);
        Assert.NotNull(summon!.Summon?.Pet);
        summon.Summon.Pet.Inventory.AddPieces(Adena, 3);

        Assert.True(await env.ReenterWithPumpAsync(shouldSucceed: true));

        using (var store = env.Db.OpenStore())
        {
            var saved = store.FindPet(CollarOid);
            Assert.NotNull(saved);
            Assert.Equal(3, saved!.Items.Single(i => i.ItemId == Adena).Count);
        }
    }

    sealed class PostgresReenterEnv : IAsyncDisposable
    {
        readonly LoginService _login;
        readonly IAccountStore _inner;
        readonly string _zoneId;

        public PostgresTestSchema Db { get; }
        public ZoneWorld World { get; }
        public ZoneSession Session { get; }
        public string Account { get; }
        public int CharacterId { get; }
        public DelayingCommitStore? DelayStore { get; }

        PostgresReenterEnv(
            PostgresTestSchema db,
            ZoneWorld world,
            ZoneSession session,
            string account,
            int characterId,
            LoginService login,
            IAccountStore inner,
            string zoneId,
            DelayingCommitStore? delayStore)
        {
            Db = db;
            World = world;
            Session = session;
            Account = account;
            CharacterId = characterId;
            _login = login;
            _inner = inner;
            _zoneId = zoneId;
            DelayStore = delayStore;
        }

        public static async Task<PostgresReenterEnv> CreateAsync(
            StoredItem[]? starter = null,
            ILedgerJournal? journal = null,
            TimeSpan? slowCommit = null,
            bool forbidSyncAccountStoreOnSimulationThread = false)
        {
            var db = PostgresTestSchema.Create();
            string account = "reent" + db.Suffix;
            using (var login = db.OpenStore())
            {
                Assert.Equal(AddAccountStatus.Created, login.TryAddAccount(account, "h", "s", 10_000, null));
                Assert.Equal(CreateCharacterStatus.Ok, login.TryAddCharacter(
                    account, "Hero", HumanClasses.Fighter, HumanClasses.RaceHuman, HumanClasses.SexMale,
                    out var created,
                    items: starter ?? [new StoredItem(Adena, 10, -1)],
                    level: 20));
                Assert.NotNull(created);
            }

            var inner = db.OpenStore();
            DelayingCommitStore? delay = slowCommit is { } slow ? new DelayingCommitStore(inner, slow) : null;
            IAccountStore accounts = delay?.Store ?? inner;
            journal ??= inner.OpenLedgerJournal();
            string zoneId = "z-" + db.Suffix;
            var world = ZoneHandoffTestKit.OwnForZone(
                zoneId,
                new ZoneWorld(
                    loadTestCombat: LoadTestCombatSettings.Disabled,
                    expertisePenalty: true,
                    trainerSpLearn: true,
                    accounts: accounts,
                    ledgerJournal: journal,
                    adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate,
                    forbidSyncAccountStoreOnSimulationThread: forbidSyncAccountStoreOnSimulationThread));
            world.StartPersistWorkers();
            var loginSvc = new LoginService(
                inner,
                ZoneHandoffTestKit.HandoffStore(inner, zoneId),
                WorldStatePunishments.Gate(inner),
                LoginServiceDependencies.Create(() => DateTimeOffset.UtcNow));
            var charId = inner.FindByName(account, "Hero")!.Id;
            var play = loginSvc.Select(account, charId);
            var session = new ZoneSession();
            ZoneHandoffTestKit.BindSessionFromHandoff(
                session, inner, zoneId, play.Value!, DateTimeOffset.UtcNow, world);
            Assert.True(await world.TryEnterAsync(session, CancellationToken.None));
            return new PostgresReenterEnv(db, world, session, account, charId, loginSvc, inner, zoneId, delay);
        }

        public async Task<(ZoneSession Session, int CharacterId)> AddAndEnterSecondAsync(string accountSuffix, string heroName)
        {
            string account = accountSuffix + Db.Suffix;
            using (var login = Db.OpenStore())
            {
                Assert.Equal(AddAccountStatus.Created, login.TryAddAccount(account, "h", "s", 10_000, null));
                Assert.Equal(CreateCharacterStatus.Ok, login.TryAddCharacter(
                    account, heroName, HumanClasses.Fighter, HumanClasses.RaceHuman, HumanClasses.SexMale,
                    out var created,
                    items: [new StoredItem(Adena, 10, -1)],
                    level: 20));
                Assert.NotNull(created);
            }

            int charId = _inner.FindByName(account, heroName)!.Id;
            await using var pump = StartCommandPump(TimeSpan.FromSeconds(15));
            var play = _login.Select(account, charId);
            Assert.True(play.Ok && play.Value != null, play.Message);
            var session = new ZoneSession();
            ZoneHandoffTestKit.BindSessionFromHandoff(
                session, _inner, _zoneId, play.Value!, DateTimeOffset.UtcNow, World);
            Assert.True(await World.TryEnterAsync(session, CancellationToken.None), session.EnterRefusal);
            return (session, charId);
        }

        public CommandPumpLease StartCommandPump(TimeSpan budget)
        {
            World.DriveRegenAffinity();
            var cts = new CancellationTokenSource(budget);
            var pump = Task.Run(() => World.PumpCommandsAsync(cts.Token), CancellationToken.None);
            return new CommandPumpLease(cts, pump);
        }

        public async Task<bool> ReenterWithPumpAsync(bool shouldSucceed)
        {
            await using var pump = StartCommandPump(TimeSpan.FromSeconds(15));
            bool ok = await World.TryEnterAsync(Session, CancellationToken.None);
            Assert.Equal(shouldSucceed, ok);
            return ok;
        }

        public readonly struct CommandPumpLease : IAsyncDisposable
        {
            readonly CancellationTokenSource _cts;
            readonly Task _pump;

            public CommandPumpLease(CancellationTokenSource cts, Task pump) => (_cts, _pump) = (cts, pump);

            public async ValueTask DisposeAsync()
            {
                _cts.Cancel();
                await _pump.ConfigureAwait(false);
                _cts.Dispose();
            }
        }

        public ValueTask DisposeAsync()
        {
            World.Dispose();
            Db.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    sealed class DelayingCommitStore
    {
        public volatile bool Armed = true;
        public TimeSpan Delay { get; }
        public IAccountStore Inner { get; }
        public IAccountStore Store { get; }

        public DelayingCommitStore(IAccountStore inner, TimeSpan delay)
        {
            Inner = inner;
            Delay = delay;
            var proxy = DispatchProxy.Create<IAccountStore, Proxy>()!;
            ((Proxy)(object)proxy).Init(Inner, this);
            Store = proxy;
        }

        class Proxy : DispatchProxy
        {
            IAccountStore _inner = null!;
            DelayingCommitStore _owner = null!;

            public void Init(IAccountStore inner, DelayingCommitStore owner)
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