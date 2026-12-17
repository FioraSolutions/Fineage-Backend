using System.Reflection;
using Fineage.Accounts;
using Fineage.Game.Economy;
using Fineage.Game.Services;
using Fineage.Testing;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// A character delete writes store rows only: the auditable ledger has one writer, the zone. The delete appends to the
/// <c>character_deleted</c> outbox inside its own transaction, and the zone posts the closing move into the destroyed
/// sink when it drains that queue — on its tick while running, and at boot after a restart — instead of leaving a
/// balance the startup audit reports as <c>ledger-orphan</c>.
/// <para>
/// The outbox exists because posting from the delete would make the login process a second ledger writer; the closing
/// rows and the outbox marks commit together, so a crash between them replays to the same rows and closes nothing twice.
/// </para>
/// </summary>
public sealed class CharacterDeleteLedgerTests
{
    const int Adena = WarehouseRules.AdenaItemId;

    [Fact]
    public async Task Hard_delete_then_restart_leaves_no_ledger_orphan()
    {
        var first = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        var player = await first.EnterAsync(items: [new StoredItem(Adena, 100, -1)]);
        await first.World.LeaveAsync(player.Session, CancellationToken.None);
        Assert.True(first.World.FlushDirtyInventoriesForTests());
        Assert.True(first.World.DrainEconomyPersistForTests());

        string account = player.Ticket.Account;
        int id = player.ObjectId;
        long destroyedBefore = first.World.LedgerForTests
            .HoldingsOf(LedgerAccount.Of(SystemAccount.Destroyed)).CountOf(Adena);
        Assert.Equal(100, first.World.LedgerForTests.HoldingsOf(LedgerAccount.Inventory(id)).CountOf(Adena));

        Assert.True(first.Store.TryHardDelete(account, id));
        Assert.Null(first.Store.FindById(account, id));
        // The delete is in the outbox, not in the ledger: the zone has not posted yet.
        Assert.Single(first.Store.ListCharacterDeletedEvents());

        // Restart: a new world over the same store and the same durable journal.
        var second = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, store: first.Store, ledgerJournal: first.Ledger);
        var report = second.World.AuditStoredState();
        Assert.DoesNotContain(report.Errors, issue => issue.Owner.Contains($"character {id} ", StringComparison.Ordinal));
        Assert.Empty(report.Errors);

        var reconcile = second.World.ReconcileEconomy("delete-restart");
        Assert.Empty(reconcile.Violations);
        Assert.True(second.World.LedgerForTests.HoldingsOf(LedgerAccount.Inventory(id)).IsEmpty);
        Assert.Empty(second.Store.ListCharacterDeletedEvents());

        // The value left through the destroyed sink in an explicit move, not by vanishing from the journal.
        Assert.Equal(100, second.World.LedgerForTests
            .HoldingsOf(LedgerAccount.Of(SystemAccount.Destroyed)).CountOf(Adena) - destroyedBefore);
        var closing = Assert.Single(second.Ledger.Entries, entry => entry.Transaction.Kind == LedgerTxKind.OwnerDeleted);
        Assert.Equal(id, closing.Transaction.Reference);
        Assert.Contains(closing.Transaction.Postings, posting => posting.Account == LedgerAccount.Inventory(id) && posting.Amount < 0);
        Assert.Contains(closing.Transaction.Postings,
            posting => posting.Account == LedgerAccount.Of(SystemAccount.Destroyed) && posting.Amount == 100);
    }

    [Fact]
    public async Task Hard_delete_closes_the_stored_warehouse_and_freight_too()
    {
        var first = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        var player = await first.EnterAsync(items: [new StoredItem(Adena, 5, -1)]);
        string account = player.Ticket.Account;
        int id = player.ObjectId;
        await first.World.LeaveAsync(player.Session, CancellationToken.None);
        Assert.True(first.World.FlushDirtyInventoriesForTests());
        Assert.True(first.World.DrainEconomyPersistForTests());
        Assert.True(first.Store.TryReplaceWarehouse(account, id, default, [new StoredItem(Adena, 9, -1)]));
        Assert.True(first.Store.TryReplaceFreight(account, id, default, [new StoredItem(Adena, 4, -1)]));

        Assert.True(first.Store.TryHardDelete(account, id));

        var second = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, store: first.Store, ledgerJournal: first.Ledger);
        Assert.Empty(second.World.AuditStoredState().Errors);
        foreach (var accountOf in new[]
                 {
                     LedgerAccount.Inventory(id), LedgerAccount.Warehouse(id), LedgerAccount.Freight(id)
                 })
        {
            Assert.True(second.World.LedgerForTests.HoldingsOf(accountOf).IsEmpty, $"{accountOf} still holds value");
        }
    }

    [Fact]
    public async Task A_running_world_closes_the_deleted_owners_ledger_without_a_restart()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        var player = await bench.EnterAsync(items: [new StoredItem(Adena, 25, -1)]);
        await bench.World.LeaveAsync(player.Session, CancellationToken.None);
        Assert.True(bench.World.FlushDirtyInventoriesForTests());
        Assert.True(bench.World.DrainEconomyPersistForTests());

        string account = player.Ticket.Account;
        int id = player.ObjectId;
        Assert.True(bench.Store.TryHardDelete(account, id));
        Assert.False(bench.World.LedgerForTests.HoldingsOf(LedgerAccount.Inventory(id)).IsEmpty);

        // No restart: the running world drains the outbox the delete wrote and closes the containers on its tick.
        Assert.Equal(1, bench.World.DrainCharacterDeletedOutboxForTests());
        Assert.Empty(bench.Store.ListCharacterDeletedEvents());

        Assert.True(bench.World.LedgerForTests.HoldingsOf(LedgerAccount.Inventory(id)).IsEmpty);
        Assert.Empty(bench.World.AuditStoredState().Errors);
        Assert.Empty(bench.World.ReconcileEconomy("delete-live-sweep").Violations);
    }

    /// <summary>
    /// A drain that wrote its closing rows and then died before the outbox marks leaves both behind: the replay finds
    /// the containers empty, posts nothing, and only finishes the marks. The outbox recovers this; the boot repair for
    /// old ghosts is not involved.
    /// </summary>
    [Fact]
    public async Task A_drain_that_died_before_the_mark_replays_without_closing_anything_twice()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        var player = await bench.EnterAsync(items: [new StoredItem(Adena, 40, -1)]);
        await bench.World.LeaveAsync(player.Session, CancellationToken.None);
        Assert.True(bench.World.FlushDirtyInventoriesForTests());
        Assert.True(bench.World.DrainEconomyPersistForTests());
        string account = player.Ticket.Account;
        int id = player.ObjectId;
        Assert.True(bench.Store.TryHardDelete(account, id));

        // Simulate the crash: the closing moves and rows landed, the event was not marked. The journal is flushed by
        // the drain's own hand-off in production, so on this restart there is nothing left to post.
        var deleted = Assert.Single(bench.Store.ListCharacterDeletedEvents());
        bench.World.StageCharacterDeletedClosureForTests(deleted);
        bench.Ledger.Flush();
        Assert.True(bench.World.LedgerForTests.HoldingsOf(LedgerAccount.Inventory(id)).IsEmpty);
        long destroyedAfterCommit = bench.World.LedgerForTests
            .HoldingsOf(LedgerAccount.Of(SystemAccount.Destroyed)).CountOf(Adena);
        int movesBefore = bench.Ledger.Entries.Count(entry => entry.Transaction.Kind == LedgerTxKind.OwnerDeleted);

        // A restart drains the same queued event: it marks it and writes no second closing move.
        var second = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, store: bench.Store, ledgerJournal: bench.Ledger);
        Assert.Empty(second.Store.ListCharacterDeletedEvents());
        Assert.Equal(destroyedAfterCommit, second.World.LedgerForTests
            .HoldingsOf(LedgerAccount.Of(SystemAccount.Destroyed)).CountOf(Adena));
        Assert.Equal(movesBefore,
            second.Ledger.Entries.Count(entry => entry.Transaction.Kind == LedgerTxKind.OwnerDeleted));
        Assert.Empty(second.World.AuditStoredState().Errors);
        Assert.Empty(second.World.ReconcileEconomy("delete-replay").Violations);
    }

    /// <summary>
    /// Mobius deletes an offline character from the character selection screen. A delete while the zone still holds the
    /// character is refused inside the delete transaction, so a session is never unwritten from under itself.
    /// </summary>
    [Fact]
    public async Task Deleting_a_character_that_is_in_the_world_is_refused()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        var player = await bench.EnterAsync(items: [new StoredItem(Adena, 7, -1)]);
        string account = player.Ticket.Account;
        int id = player.ObjectId;

        Assert.False(bench.Store.TryHardDelete(account, id));
        Assert.NotNull(bench.Store.FindById(account, id));
        Assert.Empty(bench.Store.ListCharacterDeletedEvents());

        await bench.World.LeaveAsync(player.Session, CancellationToken.None);
        Assert.True(bench.Store.TryHardDelete(account, id));
        Assert.Single(bench.Store.ListCharacterDeletedEvents());
    }

    /// <summary>
    /// A zone that crashed with a character in the world leaves a lease behind. It expires by itself, and the next zone
    /// with the same id clears its own leases at start, so the character can be deleted without waiting for the timeout.
    /// </summary>
    [Fact]
    public async Task A_character_held_by_a_crashed_zone_can_be_deleted_after_the_restart()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        var player = await bench.EnterAsync(items: [new StoredItem(Adena, 3, -1)]);
        string account = player.Ticket.Account;
        int id = player.ObjectId;

        // The zone dies with the character in the world: the session never leaves, so its lease is still in the store.
        Assert.True(bench.Store.IsCharacterInSession(id));
        Assert.False(bench.Store.TryHardDelete(account, id));

        // Restart: a new world with the same zone id holds nobody, so it drops that id's leftovers at once.
        using var restarted = new WorldBench(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            store: bench.Store,
            clock: bench.Now,
            zoneId: bench.World.SessionOwner);
        restarted.World.ReleaseCrashedSessionLeasesForTests();

        Assert.False(bench.Store.IsCharacterInSession(id));
        Assert.True(bench.Store.TryHardDelete(account, id));
    }

    /// <summary>
    /// Start-up recovery is scoped to the zone's own id: another zone's live lease is not touched.
    /// </summary>
    [Fact]
    public void Boot_lease_recovery_only_drops_this_zones_own_leases()
    {
        var store = MemoryAccountStore.InMemory();
        store.Clock = () => DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000);
        Assert.Equal(AddAccountStatus.Created, store.TryAddAccount("lease", "hash", "salt", 1, null));
        Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter("lease", "Lease", 0, 0, 0, out var created));
        int id = created!.Id;

        AccountSessionLeaseTestKit.AcquireLease(store, "lease", id, "zone-2");
        using (var zone1 = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, store: store, zoneId: "zone-1"))
        {
            zone1.World.ReleaseCrashedSessionLeasesForTests();
            Assert.True(store.IsCharacterInSession(id));
        }

        using (var zone2 = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, store: store, zoneId: "zone-2"))
        {
            zone2.World.ReleaseCrashedSessionLeasesForTests();
            Assert.False(store.IsCharacterInSession(id));
        }
    }

    /// <summary>
    /// The lease carries a deadline so a crash cannot block a delete forever, and a live session keeps pushing it. Both
    /// ends are the store's own clock, so a caller cannot make a live lease look stale.
    /// </summary>
    [Fact]
    public void A_session_lease_expires_unless_the_session_refreshes_it()
    {
        var store = MemoryAccountStore.InMemory();
        Assert.Equal(AddAccountStatus.Created, store.TryAddAccount("lease", "hash", "salt", 1, null));
        Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter("lease", "Lease", 0, 0, 0, out var created));
        int id = created!.Id;

        DateTimeOffset start = DateTimeOffset.FromUnixTimeMilliseconds(NowUnixMs());
        store.Clock = () => start;

        AccountSessionFence zone1 = AccountSessionLeaseTestKit.AcquireLease(store, "lease", id, "zone-1");
        store.Clock = () => start.AddMilliseconds(CharacterSessionLease.LengthMs - 1);
        Assert.True(store.IsCharacterInSession(id));
        store.Clock = () => start.AddMilliseconds(CharacterSessionLease.LengthMs);
        Assert.False(store.IsCharacterInSession(id));

        // A refresh moves the deadline; without one it passes.
        store.Clock = () => start.AddMilliseconds(30_000);
        Assert.True(store.TryRefreshAccountSessionLease("lease", zone1));
        store.Clock = () => start.AddMilliseconds(CharacterSessionLease.LengthMs + 1_000);
        Assert.True(store.IsCharacterInSession(id));

        // A different zone cannot take a fresh lease, and cannot refresh ours.
        Assert.Equal(
            AccountSessionLeaseAcquireStatus.HeldByOtherZone,
            store.TryAcquireAccountSessionLease("lease", id, "zone-2", Guid.NewGuid(), AccountSessionLeaseCaptureMode.HandoffTicket, out _));
        Assert.False(store.TryRefreshAccountSessionLease("lease", new AccountSessionFence(Guid.NewGuid(), zone1.Generation)));
        Assert.True(store.TryReleaseAccountSessionLease("lease", id, zone1));
        AccountSessionLeaseTestKit.AcquireLease(store, "lease", id, "zone-2");
    }

    /// <summary>
    /// A drain whose journal flush failed must not lose the closure. The in-memory ledger already closed the holdings,
    /// so a retry computes an empty move; the rows staged for the failed flush stay in the journal buffer and the retry
    /// commits those same rows with the mark. Nothing is deleted from the outbox without the ledger rows reaching the
    /// database.
    /// </summary>
    [Fact]
    public async Task A_failed_journal_flush_keeps_the_event_and_retries_the_same_rows()
    {
        var journal = new FailingOnceJournal();
        var store = new ClosedStore();
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, accounts: store.Proxy, store: store.Inner, journal: journal);
        var player = await bench.EnterAsync(items: [new StoredItem(Adena, 30, -1)]);
        await bench.World.LeaveAsync(player.Session, CancellationToken.None);
        Assert.True(bench.World.FlushDirtyInventoriesForTests());
        Assert.True(bench.World.DrainEconomyPersistForTests());
        journal.ArmFailure();

        string account = player.Ticket.Account;
        int id = player.ObjectId;
        Assert.True(store.Inner.TryHardDelete(account, id));

        // The flush fails: the event stays queued and no closing row reached the durable store.
        Assert.Equal(0, bench.World.DrainCharacterDeletedOutboxForTests());
        Assert.Single(store.Inner.ListCharacterDeletedEvents());
        Assert.DoesNotContain(journal.Durable,
            entry => entry.Transaction.Kind == LedgerTxKind.OwnerDeleted);

        // The retry commits the rows the failed flush kept, with the mark, in one transaction.
        Assert.Equal(1, bench.World.DrainCharacterDeletedOutboxForTests());
        Assert.Empty(store.Inner.ListCharacterDeletedEvents());
        var closing = Assert.Single(journal.Durable, entry => entry.Transaction.Kind == LedgerTxKind.OwnerDeleted);
        Assert.Equal(id, closing.Transaction.Reference);
        Assert.Contains(closing.Transaction.Postings,
            posting => posting.Account == LedgerAccount.Of(SystemAccount.Destroyed) && posting.Amount == 30);
        Assert.True(bench.World.LedgerForTests.HoldingsOf(LedgerAccount.Inventory(id)).IsEmpty);
        Assert.Empty(bench.World.AuditStoredState().Errors);
    }

    /// <summary>
    /// The drain commits its own closing rows only. An economy batch's row still waiting in the journal buffer belongs
    /// to the transaction that carries its bags; taking the whole buffer here would write a journal row whose bags
    /// stay unpersisted.
    /// </summary>
    [Fact]
    public async Task A_drain_commits_only_its_own_rows_not_the_rest_of_the_journal_buffer()
    {
        var journal = new FailingOnceJournal();
        var store = new ClosedStore();
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, accounts: store.Proxy, store: store.Inner, journal: journal);
        var player = await bench.EnterAsync(items: [new StoredItem(Adena, 30, -1)]);
        await bench.World.LeaveAsync(player.Session, CancellationToken.None);
        Assert.True(bench.World.FlushDirtyInventoriesForTests());
        Assert.True(bench.World.DrainEconomyPersistForTests());

        int id = player.ObjectId;
        Assert.True(store.Inner.TryHardDelete(player.Ticket.Account, id));

        // A later economy batch left its row in the buffer: it is not this drain's to commit.
        var foreign = new LedgerEntry(
            long.MaxValue - 1,
            new LedgerTransaction(new LedgerTxId(1, 0), LedgerTxKind.Loot, 0, 0, 0,
                [
                    new LedgerPosting(LedgerAccount.Inventory(id), Adena, -1),
                    new LedgerPosting(LedgerAccount.Of(SystemAccount.Untracked), Adena, 1),
                ]),
            new string('a', 64));
        journal.Append(foreign);

        Assert.Equal(1, bench.World.DrainCharacterDeletedOutboxForTests());
        Assert.Equal(1, journal.PendingFlushCount);
        Assert.DoesNotContain(journal.Durable, entry => entry.Position == foreign.Position);
        Assert.All(store.Committed, entry => Assert.Equal(LedgerTxKind.OwnerDeleted, entry.Transaction.Kind));
        Assert.Empty(store.Inner.ListCharacterDeletedEvents());
    }

    /// <summary>
    /// Durable rows land only inside the <see cref="CommitThrough"/> callback, the way <c>PostgresLedgerJournal</c>
    /// inserts them in the caller's transaction; a failing callback puts them back in the buffer.
    /// </summary>
    sealed class FailingOnceJournal : ILedgerJournal
    {
        readonly List<LedgerEntry> _durable = [];
        readonly List<LedgerEntry> _pending = [];
        bool _failNext;

        public IReadOnlyList<LedgerEntry> Durable => _durable;

        public void ArmFailure() => _failNext = true;

        public IReadOnlyList<LedgerEntry> ReadAll() => _durable.ToList();

        public void Append(LedgerEntry entry)
        {
            _pending.Add(entry);
            _pending.Sort((left, right) => left.Position.CompareTo(right.Position));
        }

        public void Flush()
        {
        }

        public int PendingFlushCount => _pending.Count;

        public void CommitWith(Action<IReadOnlyList<LedgerEntry>> write) => CommitThrough(long.MaxValue, write);

        public void CommitThrough(long position, Action<IReadOnlyList<LedgerEntry>> write)
        {
            int count = 0;
            while (count < _pending.Count && _pending[count].Position <= position)
                count++;
            var taken = _pending.GetRange(0, count);
            _pending.RemoveRange(0, count);
            if (_failNext)
            {
                _failNext = false;
                _pending.InsertRange(0, taken);
                throw new InvalidOperationException("simulated durable journal write failure");
            }

            write(taken);
            _durable.AddRange(taken);
        }
    }

    /// <summary>
    /// Store whose delete-closure commit is the database transaction: it takes the journal rows and clears the marks
    /// together, and refuses rows the journal does not hand over (as the Postgres store refuses a mismatched batch).
    /// </summary>
    sealed class ClosedStore
    {
        public MemoryAccountStore Inner { get; } = MemoryAccountStore.InMemory();
        public IAccountStore Proxy { get; }
        public int Commits { get; private set; }
        public List<LedgerEntry> Committed { get; } = [];

        public ClosedStore()
        {
            var proxy = DispatchProxy.Create<IAccountStore, Forward>()!;
            ((Forward)(object)proxy).Init(this);
            Proxy = proxy;
        }

        class Forward : DispatchProxy
        {
            ClosedStore _owner = null!;

            public void Init(ClosedStore owner) => _owner = owner;

            protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            {
                ArgumentNullException.ThrowIfNull(targetMethod);
                if (targetMethod.Name == nameof(IAccountStore.CommitEconomy))
                {
                    var bags = (IReadOnlyList<EconomyBagWrite>)args![1]!;
                    var worldState = (IReadOnlyList<WorldStateDocument>?)args[2];
                    _owner.Inner.CommitEconomy([], bags, worldState);
                    return null;
                }

                if (targetMethod.Name == nameof(IAccountStore.CommitCharacterDeletedClosures))
                {
                    var entries = (IReadOnlyList<LedgerEntry>)args![0]!;
                    var events = (IReadOnlyList<CharacterDeletedEvent>)args[1]!;
                    if (events.Count == 0)
                        return 0;
                    if (entries.Count == 0)
                        throw new InvalidOperationException("a delete closure was committed without its journal rows");
                    _owner.Commits++;
                    _owner.Committed.AddRange(entries);
                    return _owner.Inner.CommitCharacterDeletedClosures([], events);
                }

                try
                {
                    return targetMethod.Invoke(_owner.Inner, args);
                }
                catch (TargetInvocationException ex) when (ex.InnerException != null)
                {
                    throw ex.InnerException;
                }
            }
        }
    }

    static long NowUnixMs() => DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000).ToUnixTimeMilliseconds();
}
