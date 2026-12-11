using Fineage.Accounts;
using Fineage.Game.Economy;

namespace Fineage.Zone.World;

/// <summary>P1-8: ledger containers must not outlive the owners the store has.</summary>
public sealed partial class ZoneWorld
{
    /// <summary>After journal replay, expire any ground account with no live stack in the world.</summary>
    void ExpireOrphanGroundJournalAccounts()
    {
        foreach (var account in _ledger.NonEmptyGroundAccounts())
        {
            if (_byId.TryGetValue(account.OwnerId, out var live) && live.Kind == ZoneEntityKind.GroundItem)
                continue;
            var holdings = _ledger.HoldingsOf(account);
            if (holdings.IsEmpty)
                continue;
            var move = BeginLedgerMove(LedgerTxKind.Expire, 0, account.OwnerId);
            PostHoldingsToDestroyed(move, account, holdings);
            move.Commit(LedgerHoldingsOf);
            ZoneLog.Info($"ground journal expire object={account.OwnerId} on boot");
        }
    }

    /// <summary>
    /// Closes the ledger containers of every character the store deleted (#1181).
    /// <para>
    /// The delete writes <c>character_deleted</c> in its own transaction and never touches the ledger, because the zone
    /// is its only writer. This drains that outbox: post one closing move per container into
    /// <see cref="SystemAccount.Destroyed"/>, then mark the events handled — and mark them in the very transaction that
    /// writes those rows. The rows reach that transaction through the journal's own hand-off
    /// (<see cref="ILedgerJournal.CommitThrough"/>), so this drain never writes the ledger beside the journal.
    /// </para>
    /// <para>
    /// A crash before that commit leaves the events queued and no row written, so the replay writes exactly the same
    /// entries; nothing depends on a repair pass to notice the loss. An event whose containers are already empty posts
    /// nothing and is only marked.
    /// </para>
    /// <para>
    /// Only queued events are read here. A pass over every stored owner is not a tick path; the boot repair exists
    /// solely for ghosts a pre-outbox delete left behind.
    /// </para>
    /// </summary>
    /// <returns>How many events were closed.</returns>
    int DrainCharacterDeletedOutbox()
    {
        if (_accounts == null)
            return 0;

        var events = _accounts.ListCharacterDeletedEvents();
        if (events.Count == 0)
        {
            _pendingCharacterDeletedClosurePosition = 0;
            return 0;
        }

        // Only this drain's rows go into the transaction, not the whole buffer: the economy batches write their own
        // prefix together with the bags those rows depend on.
        long through = _pendingCharacterDeletedClosurePosition;
        try
        {
            StageCharacterDeletedClosures(events, ref through);
            // A previous drain whose flush failed left its rows in the journal buffer; committing through their last
            // position takes them again, so the marks and the rows still land together.
            _pendingCharacterDeletedClosurePosition = through;
            _journal.CommitThrough(
                through,
                entries => _accounts.CommitCharacterDeletedClosures(entries, events));
            _pendingCharacterDeletedClosurePosition = 0;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The journal buffer keeps the rows (CommitThrough puts them back on failure) and the outbox event stays
            // queued, so the next drain retries the same transaction instead of losing the closure.
            ZoneLog.Warn(
                $"ledger delete outbox drain failed, {events.Count} event(s) stay queued: {ex.GetType().Name}: {ex.Message}");
            return 0;
        }

        foreach (var deleted in events)
            ZoneLog.Warn($"ledger close character-deleted event={deleted.EventId} character={deleted.CharacterId}");

        return events.Count;
    }

    /// <summary>
    /// Last journal position staged for a delete closure but not yet committed. Kept across a failed flush so the retry
    /// commits those same rows with the marks: the in-memory ledger already closed the holdings, so a retry computes an
    /// empty closure and would otherwise delete the event without posting anything.
    /// </summary>
    long _pendingCharacterDeletedClosurePosition;

    /// <summary>
    /// Stages the closing moves for every queued delete and raises <paramref name="through"/> to the last position it
    /// appended. The moves reach the store's transaction through the journal's hand-off, never by a second write.
    /// </summary>
    void StageCharacterDeletedClosures(IReadOnlyList<CharacterDeletedEvent> events, ref long through)
    {
        foreach (var deleted in events)
        {
            foreach (var container in DeletedOwnerContainers)
            {
                var account = new LedgerAccount(LedgerOwnerKind.Character, deleted.CharacterId, container);
                var holdings = _ledger.HoldingsOf(account);
                if (holdings.IsEmpty)
                    continue;
                var move = BeginLedgerMove(LedgerTxKind.OwnerDeleted, 0, deleted.CharacterId);
                PostHoldingsToDestroyed(move, account, holdings);
                if (move.Stage(EmptyHoldings) is { } entry)
                    through = Math.Max(through, entry.Position);
                ZoneLog.Warn($"ledger close character-deleted event={deleted.EventId} {account} holdings={holdings}");
            }
        }
    }

    /// <summary>Containers a character owns as state; a delete closes every one of them.</summary>
    static readonly LedgerContainer[] DeletedOwnerContainers =
        [LedgerContainer.Inventory, LedgerContainer.Warehouse, LedgerContainer.Freight];

    /// <summary>How often a running world drains the delete outbox.</summary>
    const long CharacterDeletedDrainIntervalMs = 30_000;

    long _nextCharacterDeletedDrainAtUnixMs;

    /// <summary>
    /// Simulation-tick drain of <see cref="DrainCharacterDeletedOutbox"/>, on the slow stage. The interval is measured on
    /// simulation time, the same clock the stage is driven by, so slowing the world does not make the queue rarer than
    /// the stage that drains it.
    /// </summary>
    void TickDrainCharacterDeletedOutbox(long nowUnixMs)
    {
        if (nowUnixMs < _nextCharacterDeletedDrainAtUnixMs)
            return;
        _nextCharacterDeletedDrainAtUnixMs = nowUnixMs + CharacterDeletedDrainIntervalMs;
        DrainCharacterDeletedOutbox();
    }

    /// <summary>
    /// One-time boot pass over every stored owner. The outbox is the normal path; this exists only for ghosts already in
    /// production — an owner a delete removed before the outbox existed, whose ledger containers were never closed, so
    /// the store has no such row while the ledger still projects value for it. It is never run on a tick: a full owner
    /// scan beside the queue would be both expensive and a second path for the same event.
    /// </summary>
    void RepairGhostLedgerOwnersOnBoot()
    {
        if (_accounts == null)
            return;

        // Queue first: deletes since the last run are the normal path, and the scan below only handles the legacy ones.
        DrainCharacterDeletedOutbox();

        HashSet<int>? characters = null;
        HashSet<int>? pets = null;
        HashSet<int>? clans = null;
        bool StillStored(LedgerAccount account) => account.Owner switch
        {
            LedgerOwnerKind.Character => (characters ??= [.. _accounts.ListCharacterIds()]).Contains(account.OwnerId),
            LedgerOwnerKind.Pet => (pets ??= [.. _accounts.ListPetIds()]).Contains(account.OwnerId),
            LedgerOwnerKind.Clan => (clans ??= [.. _accounts.ListClans().Select(clan => clan.Id)]).Contains(account.OwnerId),
            _ => true
        };

        int repaired = 0;
        foreach (var (account, holdings) in _ledger.NonEmptyAccounts())
        {
            if (account.IsSystem || !Fineage.Zone.Persistence.StoredStateAudit.IsOwnedContainer(account))
                continue;
            if (StillStored(account))
                continue;
            var move = BeginLedgerMove(LedgerTxKind.OwnerDeleted, 0, account.OwnerId);
            PostHoldingsToDestroyed(move, account, holdings);
            move.Commit(EmptyHoldings);
            ZoneLog.Warn($"ledger boot repair ghost-owner {account} holdings={holdings}");
            repaired++;
        }

        if (repaired > 0)
            ZoneLog.Info($"ledger boot repair: closed {repaired} container(s) of owners the store no longer has");
    }

    static LedgerHoldings EmptyHoldings(LedgerAccount account) => new();

    /// <summary>Drains the outbox the way a tick does, without waiting for the interval.</summary>
    internal int DrainCharacterDeletedOutboxForTests() => DrainCharacterDeletedOutbox();

    /// <summary>
    /// Drops the leases this zone's own id holds, once at start. After a restart the process holds nobody in the world,
    /// so every lease in its name is a leftover of the process that died with someone inside.
    /// <para>
    /// This is the complement of the deadline, not a second mechanism: a lease still expires without a heartbeat, and
    /// this only avoids waiting out that timeout for characters the zone provably no longer holds.
    /// </para>
    /// </summary>
    void ReleaseCrashedSessionLeases()
    {
        if (_accounts == null)
            return;
        try
        {
            int released = _accounts.ReleaseSessionLeases([SessionOwner]);
            if (released > 0)
                ZoneLog.Info($"session lease recovery: released {released} lease(s) of zone={SessionOwner}");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Not fatal: the leases still expire by heartbeat, so a delete becomes possible without this pass.
            ZoneLog.Warn($"session lease recovery failed zone={SessionOwner}: {ex.Message}");
        }
    }

    /// <summary>Test hook: the start-up lease recovery above.</summary>
    internal void ReleaseCrashedSessionLeasesForTests() => ReleaseCrashedSessionLeases();

    /// <summary>
    /// Test hook: stages one event's closing moves into the journal and hands the rows to the store with the marks, the
    /// way a drain that then died after that commit leaves things.
    /// </summary>
    internal void StageCharacterDeletedClosureForTests(CharacterDeletedEvent deleted)
    {
        long through = 0;
        StageCharacterDeletedClosures([deleted], ref through);
        _pendingCharacterDeletedClosurePosition = through;
        _journal.CommitThrough(through, entries => _accounts!.CommitCharacterDeletedClosures(entries, [deleted]));
        _pendingCharacterDeletedClosurePosition = 0;
    }

    /// <summary>Posts everything an account holds out of it and into the destroyed sink, pieces included.</summary>
    static void PostHoldingsToDestroyed(LedgerMove move, LedgerAccount account, LedgerHoldings holdings)
    {
        move.Observe(account, holdings);
        var destroyed = LedgerAccount.Of(SystemAccount.Destroyed);
        foreach (int itemId in holdings.Counts.Keys.Union(holdings.Instances.Values).Distinct().Order())
        {
            long count = holdings.CountOf(itemId);
            if (count == 0)
                continue;
            var pieces = holdings.Instances.Where(pair => pair.Value == itemId).Select(pair => pair.Key).ToList();
            if (pieces.Count != 0)
                move.Post(account, itemId, -count, pieces);
            else
                move.Post(account, itemId, -count);
            move.Post(destroyed, itemId, count);
        }
    }
}
