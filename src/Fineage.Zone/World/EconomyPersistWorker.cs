using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Threading.Channels;
using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Economy;
using Fineage.Protocol.Telemetry;
using EconomyFenceSupersededException = Fineage.Accounts.EconomyFenceSupersededException;

namespace Fineage.Zone.World;

internal enum EconomyFlushResult
{
    NoWork,
    Queued,
    QueueFull,
    ReservationConflict,
}

/// <summary>
/// Non-blocking economy durable commits. Simulation only <see cref="TryEnqueue"/>; completions are drained on the
/// simulation thread via <see cref="DrainCompletions"/>.
/// </summary>
internal sealed class EconomyPersistService
{
    internal const string EconomyCommitFailed = "economy_commit_failed: auditable economy commit failed";
    public const int DefaultQueueCapacity = 64;

    internal static int QueueCapacity =>
        int.TryParse(Environment.GetEnvironmentVariable("FINEAGE_ECONOMY_PERSIST_QUEUE_CAPACITY"), out int cap) && cap > 0
            ? cap
            : DefaultQueueCapacity;

    public const string PersistQueueFullReject = "persist_queue_full";

    readonly IAccountStore? _store;
    readonly ILedgerJournal _journal;
    readonly WorldAffinity _affinity;
    readonly EconomyReservation _reservations;
    readonly int _queueCapacity;
    readonly Channel<EconomyPersistWork> _queue;
    readonly ConcurrentQueue<EconomyPersistCompletion> _completions = new();
    readonly Channel<bool> _completed = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
    // One count per queued work item, plus one at Stop. The worker blocks on it on its own thread; waiting on the
    // channel's WaitToReadAsync there resumed through the thread pool, so a starved pool left queued batches
    // unwritten until their logout callers timed out (#1110).
    readonly SemaphoreSlim _available = new(0);
    readonly ConcurrentDictionary<ulong, PendingBatch> _pending = new();
    readonly Action<string> _warn;
    Thread? _thread;
    int _running;
    int _stopping;
    int _inFlight;
    int _queued;
    long _commitFailures;
    long _oldestEnqueueTimestamp;
    long _nextBatchId;

    // A failed batch leaves its journal rows buffered and its bags dirty until the world restores them. A batch taken
    // before that restore carries later rows but not those bags; writing it would put the failed batch's rows (the
    // buffered prefix) on disk without their bags. Such batches fail too and are retaken after the restore.
    readonly Lock _holdBack = new();
    ulong _failedBatch;
    ulong _heldBackUntil;
    EconomyHoldBackReason _holdBackReason;

    enum EconomyHoldBackReason
    {
        CommitFailed,
        FenceSuperseded,
    }

    public EconomyPersistService(
        IAccountStore? store,
        ILedgerJournal journal,
        WorldAffinity affinity,
        int? queueCapacity = null)
    {
        ArgumentNullException.ThrowIfNull(journal);
        ArgumentNullException.ThrowIfNull(affinity);
        int capacity = queueCapacity is > 0 ? queueCapacity.Value : QueueCapacity;
        if (capacity < 1)
            throw new ArgumentOutOfRangeException(nameof(queueCapacity));
        _queueCapacity = capacity;
        _store = store;
        _journal = journal;
        _affinity = affinity;
        _reservations = new EconomyReservation();
        _warn = ZoneLog.Warn;
        _queue = Channel.CreateBounded<EconomyPersistWork>(new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false,
        });
    }

    public EconomyReservation Reservations => _reservations;

    /// <summary>
    /// When set, step batches use offline commit under a new handoff lease while this character's logout save is still
    /// registered (#1116 fast relog).
    /// </summary>
    internal Func<int, bool>? LogoutSavePendingForCharacter { get; set; }

    /// <summary>
    /// When set, characters registered at evict/logout while economy was in flight commit offline after handoff (#1581).
    /// </summary>
    internal Func<int, bool>? EconomyEvictedHandoffCharacter { get; set; }

    public Task WaitForCompletionSignalAsync(CancellationToken ct) =>
        _completed.Reader.ReadAsync(ct).AsTask();

    public bool IsRunning => Volatile.Read(ref _running) == 1;

    public int PendingCount => _queued + _inFlight;

    /// <summary>Batches handed to the worker that have not finished through <see cref="DrainCompletions"/> yet.</summary>
    internal int UnfinishedBatchCount => _pending.Count;

    public double OldestAgeMilliseconds
    {
        get
        {
            if (PendingCount == 0)
                return 0;
            long oldest = Volatile.Read(ref _oldestEnqueueTimestamp);
            return oldest == 0 ? 0 : Stopwatch.GetElapsedTime(oldest).TotalMilliseconds;
        }
    }

    public int LastWriterThreadId { get; private set; }

    Func<int>? _pendingTelemetryProbe;
    Func<double>? _oldestTelemetryProbe;

    public void Start()
    {
        Volatile.Write(ref _stopping, 0);
        _pendingTelemetryProbe = () => PendingCount;
        _oldestTelemetryProbe = () => OldestAgeMilliseconds;
        FineageTelemetry.EconomyPersistPendingCount = _pendingTelemetryProbe;
        FineageTelemetry.EconomyPersistOldestAgeMs = _oldestTelemetryProbe;
        if (_running == 1)
            return;
        Interlocked.Exchange(ref _running, 1);
        _thread = new Thread(Loop)
        {
            IsBackground = true,
            Name = "fineage-economy-persist",
        };
        _thread.Start();
    }

    public void Stop()
    {
        Volatile.Write(ref _stopping, 1);
        DrainWorkerOnCallerThread();
        Interlocked.Exchange(ref _running, 0);
        _queue.Writer.TryComplete();
        _completed.Writer.TryComplete();
        _available.Release();
        _thread?.Join(TimeSpan.FromSeconds(5));
        _thread = null;
        if (ReferenceEquals(FineageTelemetry.EconomyPersistPendingCount, _pendingTelemetryProbe))
            FineageTelemetry.EconomyPersistPendingCount = null;
        if (ReferenceEquals(FineageTelemetry.EconomyPersistOldestAgeMs, _oldestTelemetryProbe))
            FineageTelemetry.EconomyPersistOldestAgeMs = null;
    }

    /// <summary>
    /// Hand a dirty economy batch to the persist worker without blocking.
    /// This is the simulation thread's only economy-persist entry point, so it must stay
    /// non-blocking: no SQL, no wait, no <c>Drain</c>. The batch commits on the worker and
    /// reports back through the completion queue that <c>DrainCompletions</c> pumps.
    /// </summary>
    public EconomyFlushResult TryEnqueue(
        EconomyPersistBatch batch,
        int? discardWithoutPublish,
        IReadOnlyList<ZoneCommandIngress.Applied>? heldReplies,
        Action<EconomyPersistBatch> restore) =>
        TryEnqueue(batch, discardWithoutPublish, heldReplies, restore, out _);

    /// <summary>
    /// The same hand-off, also returning this batch's own outcome: it completes once <see cref="DrainCompletions"/> has
    /// finished the batch (published on success, restored on failure). Null unless the result is
    /// <see cref="EconomyFlushResult.Queued"/>.
    /// </summary>
    public EconomyFlushResult TryEnqueue(
        EconomyPersistBatch batch,
        int? discardWithoutPublish,
        IReadOnlyList<ZoneCommandIngress.Applied>? heldReplies,
        Action<EconomyPersistBatch> restore,
        out Task<bool>? finished)
    {
        ArgumentNullException.ThrowIfNull(batch);
        finished = null;

        // A world with no hosted simulation (tests, admin hooks, tools) has no worker thread. Enqueueing there would
        // leave the batch in the queue until some later drain the caller does not run, so the write is committed on
        // the caller instead — the same rule ZoneCharacterPersist uses for a world without its worker.
        if (!IsRunning)
        {
            ulong inlineId = (ulong)Interlocked.Increment(ref _nextBatchId);
            var inline = new EconomyPersistWork
            {
                BatchId = inlineId,
                Batch = batch,
                EnqueuedAt = Stopwatch.GetTimestamp(),
            };
            var inlinePending = new PendingBatch(batch, discardWithoutPublish, heldReplies?.ToList(), []);
            _pending[inlineId] = inlinePending;
            var outcome = Apply(inline);
            if (outcome.Kind == EconomyPersistCompletionKind.Failed)
                Interlocked.Increment(ref _commitFailures);
            _completions.Enqueue(new EconomyPersistCompletion(inlineId, outcome.Kind, outcome.SupersededCharacterIds));
            _completed.Writer.TryWrite(true);
            finished = inlinePending.Finished.Task;
            return EconomyFlushResult.Queued;
        }

        var charIds = CharacterIdsOf(batch);
        if (!_reservations.TryReserve(charIds))
        {
            restore(batch);
            return EconomyFlushResult.ReservationConflict;
        }

        ulong batchId = (ulong)Interlocked.Increment(ref _nextBatchId);
        var work = new EconomyPersistWork
        {
            BatchId = batchId,
            Batch = batch,
            EnqueuedAt = Stopwatch.GetTimestamp(),
        };

        // The pending entry and the queued count are published before the work is visible to the worker. The worker
        // commits the batch and enqueues its completion as soon as it reads it; a completion that arrives before its
        // entry exists is dropped by Finish, which strands the held command replies forever (the caller waits on a
        // reply no one will complete).
        var pendingBatch = new PendingBatch(batch, discardWithoutPublish, heldReplies?.ToList(), charIds);
        _pending[batchId] = pendingBatch;
        Interlocked.Increment(ref _queued);
        if (_oldestEnqueueTimestamp == 0)
            Volatile.Write(ref _oldestEnqueueTimestamp, work.EnqueuedAt);

        if (!_queue.Writer.TryWrite(work))
        {
            _pending.TryRemove(batchId, out _);
            Interlocked.Decrement(ref _queued);
            _reservations.Release(charIds);
            restore(batch);
            return EconomyFlushResult.QueueFull;
        }

        _available.Release();
        finished = pendingBatch.Finished.Task;
        return EconomyFlushResult.Queued;
    }

    public int DrainCompletions(ZoneWorld world)
    {
        int drained = 0;
        while (_completions.TryDequeue(out var completion))
        {
            drained++;
            Finish(world, completion);
        }

        return drained;
    }

    /// <summary>
    /// Logout / shutdown / off-step callers: wait for every queued batch and report whether all of them committed.
    /// The completions it pumps are world state, so the caller must already hold the world turn.
    /// </summary>
    public bool WaitForAllBatches(TimeSpan budget, ZoneWorld world)
    {
        EconomyPersistThreading.AssertNoBlockingWaitOnSimulationThread(world.InSimulationStep, "WaitForAllBatches");
        long failuresBefore = Volatile.Read(ref _commitFailures);
        long deadline = Stopwatch.GetTimestamp() + (long)(budget.TotalSeconds * Stopwatch.Frequency);
        while (PendingCount > 0 || !_pending.IsEmpty)
        {
            if (!_completions.IsEmpty)
            {
                using (_affinity.Step())
                    DrainCompletions(world);
            }

            if (Stopwatch.GetTimestamp() >= deadline)
                return false;
            Thread.Sleep(5);
        }

        return Volatile.Read(ref _commitFailures) == failuresBefore;
    }

    /// <summary>
    /// Off-step callers (logout, kick, an admin or request path): wait for one batch of their own, not for every batch
    /// in flight. The world turn is taken only around each <see cref="DrainCompletions"/> (completions publish world
    /// state) and never across the sleep, so the simulation step and other leavers keep running while this caller
    /// waits on Postgres. A caller that already holds the turn keeps it (the monitor is reentrant), as before.
    /// </summary>
    public bool WaitForBatch(Task<bool> finished, TimeSpan budget, ZoneWorld world)
    {
        ArgumentNullException.ThrowIfNull(finished);
        EconomyPersistThreading.AssertNoBlockingWaitOnSimulationThread(world.InSimulationStep, nameof(WaitForBatch));
        long deadline = Stopwatch.GetTimestamp() + (long)(budget.TotalSeconds * Stopwatch.Frequency);
        while (!finished.IsCompleted)
        {
            if (!_completions.IsEmpty)
            {
                using (_affinity.Step())
                    DrainCompletions(world);
                continue;
            }

            if (Stopwatch.GetTimestamp() >= deadline)
                return false;
            finished.Wait(TimeSpan.FromMilliseconds(5));
        }

        return finished.Result;
    }

    /// <summary>
    /// Off-step: wait until no batch in flight holds a reservation on any of <paramref name="characterIds"/>, draining
    /// completions under the world turn only (same rule as <see cref="WaitForBatch"/>).
    /// </summary>
    public bool WaitForReservations(IReadOnlyCollection<int> characterIds, TimeSpan budget, ZoneWorld world)
    {
        ArgumentNullException.ThrowIfNull(characterIds);
        EconomyPersistThreading.AssertNoBlockingWaitOnSimulationThread(world.InSimulationStep, nameof(WaitForReservations));
        long deadline = Stopwatch.GetTimestamp() + (long)(budget.TotalSeconds * Stopwatch.Frequency);
        while (true)
        {
            Task<bool>? blocking = null;
            foreach (var pending in _pending.Values)
            {
                if (pending.CharacterIds.Exists(characterIds.Contains))
                {
                    blocking = pending.Finished.Task;
                    break;
                }
            }

            if (blocking == null)
                return true;
            if (!_completions.IsEmpty)
            {
                using (_affinity.Step())
                    DrainCompletions(world);
                continue;
            }

            if (Stopwatch.GetTimestamp() >= deadline)
                return false;
            blocking.Wait(TimeSpan.FromMilliseconds(5));
        }
    }

    /// <summary>
    /// Off-step re-enter: every batch touching <paramref name="characterId"/> must finish successfully before load.
    /// </summary>
    public bool WaitForCharacterEconomyQuiescence(int characterId, TimeSpan budget, ZoneWorld world, CancellationToken ct)
    {
        EconomyPersistThreading.AssertNoBlockingWaitOnSimulationThread(world.InSimulationStep, nameof(WaitForCharacterEconomyQuiescence));
        long deadline = Stopwatch.GetTimestamp() + (long)(budget.TotalSeconds * Stopwatch.Frequency);
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            if (!_completions.IsEmpty)
            {
                using (_affinity.Step())
                    DrainCompletions(world);
            }

            PendingBatch? active = null;
            foreach (var pending in _pending.Values)
            {
                if (pending.CharacterIds.Contains(characterId))
                {
                    active = pending;
                    break;
                }
            }

            if (active == null)
            {
                if (world.IsEconomyInFlight(characterId))
                {
                    if (Stopwatch.GetTimestamp() >= deadline)
                        return false;
                    Thread.Sleep(5);
                    continue;
                }

                return true;
            }

            if (active.Finished.Task.IsCompleted)
            {
                if (!active.Finished.Task.Result)
                    return false;
                continue;
            }

            if (Stopwatch.GetTimestamp() >= deadline)
                return false;
            if (!active.Finished.Task.Wait(TimeSpan.FromMilliseconds(5)))
                continue;
            if (!active.Finished.Task.Result)
                return false;
        }
    }

    /// <summary>
    /// Waits until <see cref="ZoneWorld"/> can retry enqueueing this character's dirty economy (queue/reservation).
    /// </summary>
    public bool WaitForReenterEnqueueUnblock(int characterId, TimeSpan budget, ZoneWorld world, CancellationToken ct)
    {
        EconomyPersistThreading.AssertNoBlockingWaitOnSimulationThread(world.InSimulationStep, nameof(WaitForReenterEnqueueUnblock));
        long deadline = Stopwatch.GetTimestamp() + (long)(budget.TotalSeconds * Stopwatch.Frequency);
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            if (!_completions.IsEmpty)
            {
                using (_affinity.Step())
                    DrainCompletions(world);
            }

            Task<bool>? waitOn = null;
            foreach (var pending in _pending.Values)
            {
                if (pending.CharacterIds.Contains(characterId))
                {
                    waitOn = pending.Finished.Task;
                    break;
                }
            }

            if (waitOn == null && PendingCount >= _queueCapacity)
            {
                foreach (var pending in _pending.Values)
                {
                    waitOn = pending.Finished.Task;
                    break;
                }
            }

            if (waitOn == null && !_reservations.IsReserved(characterId) && !world.IsEconomyInFlight(characterId))
                return true;

            if (waitOn != null && waitOn.IsCompleted)
            {
                if (!waitOn.Result)
                    return false;
                continue;
            }

            if (Stopwatch.GetTimestamp() >= deadline)
                return false;
            if (waitOn != null)
                waitOn.Wait(TimeSpan.FromMilliseconds(5));
            else
                Thread.Sleep(5);
        }
    }

    /// <summary>The failed batch a later one waits on, or null when <paramref name="batchId"/> may write.</summary>
    ulong? HeldBack(ulong batchId)
    {
        lock (_holdBack)
            return batchId > _failedBatch && batchId < _heldBackUntil ? _failedBatch : null;
    }

    void HoldBackAfter(ulong batchId, EconomyHoldBackReason reason)
    {
        lock (_holdBack)
        {
            // A batch that was itself held back never wrote, so it opens no new gap.
            if (batchId > _failedBatch && batchId < _heldBackUntil)
                return;
            _failedBatch = batchId;
            _heldBackUntil = ulong.MaxValue;
            _holdBackReason = reason;
        }
    }

    /// <summary>World turn, after a failed batch's bags are dirty again: every batch taken from now on carries them.</summary>
    void ReleaseHoldBack(ulong restoredBatchId)
    {
        lock (_holdBack)
        {
            if (restoredBatchId == _failedBatch)
            {
                // Block every batch id already handed out (<see cref="_nextBatchId"/>), not only restored+1, so
                // nothing queued before the restore can write without the failed bags. New ids may commit after restore.
                _heldBackUntil = (ulong)Volatile.Read(ref _nextBatchId) + 1;
            }
        }
    }

    internal static List<int> CharacterIdsOfBatch(EconomyPersistBatch batch) => CharacterIdsOf(batch);

    void Finish(ZoneWorld world, EconomyPersistCompletion completion)
    {
        if (!_pending.TryRemove(completion.BatchId, out var pending))
            return;

        _reservations.Release(pending.CharacterIds);
        switch (completion.Kind)
        {
            case EconomyPersistCompletionKind.Written:
                world.PublishStolenEconomyInternal(pending.Batch, pending.DiscardWithoutPublish);
                if (pending.HeldReplies is { Count: > 0 })
                    ZoneCommandIngress.Complete(pending.HeldReplies);
                pending.Finished.TrySetResult(true);
                break;
            case EconomyPersistCompletionKind.FenceSuperseded:
                world.AbandonSupersededEconomyBatch(
                    pending.Batch, completion.SupersededCharacterIds ?? [], pending.HeldReplies);
                ReleaseHoldBack(completion.BatchId);
                pending.Finished.TrySetResult(false);
                break;
            case EconomyPersistCompletionKind.HeldBackBehindSuperseded:
                world.RestoreDirtyEconomyInternal(pending.Batch);
                if (pending.HeldReplies is { Count: > 0 })
                    world.CarryRepliesForSupersededHoldBack(pending.HeldReplies);
                pending.Finished.TrySetResult(false);
                break;
            default:
                world.RestoreDirtyEconomyInternal(pending.Batch);
                ReleaseHoldBack(completion.BatchId);
                if (pending.HeldReplies is { Count: > 0 })
                    ZoneCommandIngress.AnswerAfterFlush(
                        pending.HeldReplies, committed: false, pending.CharacterIds.ToHashSet(), EconomyCommitFailed);
                pending.Finished.TrySetResult(false);
                break;
        }
    }

    /// <summary>
    /// Merges immutable steal snapshots into commit bags on the persist worker only (#1576).
    /// </summary>
    internal static List<EconomyBagWrite> MaterializeEconomyBags(EconomyPersistBagSteal steal)
    {
        var byId = new Dictionary<int, EconomyBagWrite>();
        foreach (var row in steal.Inventories)
        {
            byId[row.CharacterId] = new EconomyBagWrite(row.Account, row.CharacterId)
            {
                Inventory = row.Inventory,
                SessionFence = row.SessionFence,
            };
        }

        foreach (var row in steal.Warehouses)
        {
            var bag = BagFor(byId, row.Account, row.CharacterId);
            bag.Warehouse = row.Warehouse;
            bag.SessionFence = row.SessionFence;
        }

        foreach (var row in steal.Freight)
        {
            var bag = BagFor(byId, row.Account, row.CharacterId);
            bag.Freight = row.Freight;
            bag.SessionFence = row.SessionFence;
        }

        var liveInventoryIds = steal.Inventories.Select(t => t.CharacterId).ToHashSet();
        var liveWarehouseIds = steal.Warehouses.Select(t => t.CharacterId).ToHashSet();
        var liveFreightIds = steal.Freight.Select(t => t.CharacterId).ToHashSet();
        foreach (var extra in steal.OfflineBags)
        {
            var bag = BagFor(byId, extra.Account, extra.CharacterId);
            if (extra.Inventory != null && !liveInventoryIds.Contains(extra.CharacterId))
                bag.Inventory = extra.Inventory;
            if (extra.Warehouse != null && !liveWarehouseIds.Contains(extra.CharacterId))
                bag.Warehouse = extra.Warehouse;
            if (extra.Freight != null && !liveFreightIds.Contains(extra.CharacterId))
                bag.Freight = extra.Freight;
        }

        return byId.Values.ToList();
    }

    static EconomyBagWrite BagFor(Dictionary<int, EconomyBagWrite> byId, string account, int objectId)
    {
        if (!byId.TryGetValue(objectId, out var bag))
            byId[objectId] = bag = new EconomyBagWrite(account, objectId);
        return bag;
    }

    static List<int> CharacterIdsOf(EconomyPersistBatch batch)
    {
        var ids = new HashSet<int>();
        foreach (var (objectId, _, _) in batch.Inventories)
            ids.Add(objectId);
        foreach (var (objectId, _) in batch.Warehouses)
            ids.Add(objectId);
        foreach (var (objectId, _) in batch.Freight)
            ids.Add(objectId);
        foreach (var bag in batch.OfflineBags)
            ids.Add(bag.CharacterId);
        foreach (var bag in batch.Bags)
            ids.Add(bag.CharacterId);
        foreach (var pet in batch.PetBags)
            ids.Add(pet.OwnerCharacterId);
        return ids.ToList();
    }

    void Loop()
    {
        while (true)
        {
            _available.Wait(TimeSpan.FromMilliseconds(100));
            while (_queue.Reader.TryRead(out var work))
            {
                Interlocked.Decrement(ref _queued);
                Interlocked.Increment(ref _inFlight);
                if (_queued == 0)
                    Volatile.Write(ref _oldestEnqueueTimestamp, 0);

                var outcome = Apply(work);
                if (outcome.Kind == EconomyPersistCompletionKind.Failed)
                    Interlocked.Increment(ref _commitFailures);
                _completions.Enqueue(new EconomyPersistCompletion(work.BatchId, outcome.Kind, outcome.SupersededCharacterIds));
                _completed.Writer.TryWrite(true);
                Interlocked.Decrement(ref _inFlight);
            }

            if (_queue.Reader.Completion.IsCompleted && Volatile.Read(ref _running) == 0)
                return;
        }
    }

    void DrainWorkerOnCallerThread()
    {
        // Stop runs on the shutdown thread, never inside a step body.
        while (_queue.Reader.TryRead(out var work))
        {
            // The worker loop counts its reads down; this drain has to as well, or PendingCount stays above zero
            // forever after a stop and a shutdown reconcile reads a quiescent economy as in flight.
            Interlocked.Decrement(ref _queued);
            var outcome = Apply(work);
            if (outcome.Kind == EconomyPersistCompletionKind.Failed)
                Interlocked.Increment(ref _commitFailures);
            _completions.Enqueue(new EconomyPersistCompletion(work.BatchId, outcome.Kind, outcome.SupersededCharacterIds));
            _completed.Writer.TryWrite(true);
        }
    }

    /// <summary>
    /// Logout commits may run after handoff bumps the lease (offline fence). Other batches keep fail-closed fencing:
    /// only the captured fence counts; a stale capture never adopts the active lease (#1581).
    /// </summary>
    List<EconomyBagWrite> ResolveBagsForApply(
        ulong batchId,
        IReadOnlyList<EconomyBagWrite> bags,
        bool forceOfflineHandoff = false)
    {
        if (_store == null || bags.Count == 0)
            return bags.ToList();
        if (!_pending.TryGetValue(batchId, out PendingBatch? pending))
            return bags.ToList();

        int? logoutCharacterId = pending.DiscardWithoutPublish;
        var resolved = new List<EconomyBagWrite>(bags.Count);
        var superseded = new List<int>();
        foreach (EconomyBagWrite bag in bags)
        {
            bool logoutOfflineWhenStale = logoutCharacterId == bag.CharacterId
                || EconomyEvictedHandoffCharacter?.Invoke(bag.CharacterId) == true
                || forceOfflineHandoff
                || LogoutSavePendingForCharacter?.Invoke(bag.CharacterId) == true;
            var outcome = _store.ResolveEconomyOwnerBagFence(
                bag.Account,
                bag.CharacterId,
                bag.SessionFence,
                logoutOfflineWhenStale);
            if (outcome.Status == AccountSessionFencePersistStatus.Superseded
                && (EconomyEvictedHandoffCharacter?.Invoke(bag.CharacterId) == true
                    || LogoutSavePendingForCharacter?.Invoke(bag.CharacterId) == true
                    || forceOfflineHandoff))
            {
                // Handoff/relog path: stale fence must land offline, not abandon (#1581).
                AppendResolvedBag(resolved, bag, default);
                continue;
            }

            switch (outcome.Status)
            {
                case AccountSessionFencePersistStatus.Ready:
                    AppendResolvedBag(resolved, bag, outcome.Fence);
                    break;
                case AccountSessionFencePersistStatus.Offline:
                    AppendResolvedBag(resolved, bag, default);
                    break;
                case AccountSessionFencePersistStatus.Superseded:
                    superseded.Add(bag.CharacterId);
                    break;
            }
        }

        if (superseded.Count > 0)
            throw new EconomyFenceSupersededException(superseded);

        return resolved;
    }

    List<EconomyPetBagWrite> ResolvePetBagsForApply(
        ulong batchId,
        IReadOnlyList<EconomyPetBagWrite> petBags,
        bool forceOfflineHandoff = false)
    {
        if (_store == null || petBags.Count == 0)
            return petBags.ToList();
        if (!_pending.TryGetValue(batchId, out PendingBatch? pending))
            return petBags.ToList();

        int? logoutCharacterId = pending.DiscardWithoutPublish;
        var resolved = new List<EconomyPetBagWrite>(petBags.Count);
        var superseded = new List<int>();
        foreach (EconomyPetBagWrite pet in petBags)
        {
            bool logoutOfflineWhenStale = logoutCharacterId == pet.OwnerCharacterId
                || EconomyEvictedHandoffCharacter?.Invoke(pet.OwnerCharacterId) == true
                || forceOfflineHandoff
                || LogoutSavePendingForCharacter?.Invoke(pet.OwnerCharacterId) == true;
            var outcome = _store.ResolveEconomyOwnerBagFence(
                pet.Account,
                pet.OwnerCharacterId,
                pet.SessionFence,
                logoutOfflineWhenStale);
            if (outcome.Status == AccountSessionFencePersistStatus.Superseded
                && (EconomyEvictedHandoffCharacter?.Invoke(pet.OwnerCharacterId) == true
                    || LogoutSavePendingForCharacter?.Invoke(pet.OwnerCharacterId) == true
                    || forceOfflineHandoff))
            {
                AppendResolvedPet(resolved, pet, default);
                continue;
            }

            switch (outcome.Status)
            {
                case AccountSessionFencePersistStatus.Ready:
                    AppendResolvedPet(resolved, pet, outcome.Fence);
                    break;
                case AccountSessionFencePersistStatus.Offline:
                    AppendResolvedPet(resolved, pet, default);
                    break;
                case AccountSessionFencePersistStatus.Superseded:
                    superseded.Add(pet.OwnerCharacterId);
                    break;
            }
        }

        if (superseded.Count > 0)
            throw new EconomyFenceSupersededException(superseded);

        return resolved;
    }

    static void SyncPetEconomyFlagsToBatch(List<EconomyPetBagWrite> batchPets, IReadOnlyList<EconomyPetBagWrite> appliedPets)
    {
        foreach (EconomyPetBagWrite applied in appliedPets)
        {
            for (int i = 0; i < batchPets.Count; i++)
            {
                if (batchPets[i].ControlObjectId != applied.ControlObjectId)
                    continue;
                batchPets[i].EconomyInsertedNewRow = applied.EconomyInsertedNewRow;
                break;
            }
        }
    }

    static void AppendResolvedBag(List<EconomyBagWrite> resolved, EconomyBagWrite bag, AccountSessionFence fence)
    {
        if (fence.Equals(bag.SessionFence))
        {
            resolved.Add(bag);
            return;
        }

        resolved.Add(new EconomyBagWrite(bag.Account, bag.CharacterId)
        {
            Inventory = bag.Inventory,
            Warehouse = bag.Warehouse,
            Freight = bag.Freight,
            SessionFence = fence,
        });
    }

    static void AppendResolvedPet(List<EconomyPetBagWrite> resolved, EconomyPetBagWrite pet, AccountSessionFence fence)
    {
        if (fence.Equals(pet.SessionFence))
        {
            resolved.Add(pet);
            return;
        }

        resolved.Add(CopyPetWrite(pet, fence));
    }

    static EconomyPetBagWrite CopyPetWrite(EconomyPetBagWrite pet, AccountSessionFence fence) =>
        new(pet.Account, pet.OwnerCharacterId, pet.ControlObjectId)
        {
            Items = pet.Items,
            UpsertRow = pet.UpsertRow,
            DeletePetRow = pet.DeletePetRow,
            ReplaceFullPetRow = pet.ReplaceFullPetRow,
            EconomyInsertedNewRow = pet.EconomyInsertedNewRow,
            SessionFence = fence,
        };

    ApplyOutcome Apply(EconomyPersistWork work)
    {
        long started = Stopwatch.GetTimestamp();
        try
        {
            LastWriterThreadId = Environment.CurrentManagedThreadId;
            if (work.Batch.Bags.Count == 0 && work.Batch.BagSteal is { } steal)
            {
                long bagsStart = Stopwatch.GetTimestamp();
                work.Batch.Bags = MaterializeEconomyBags(steal);
                ZoneWorld.RecordEconomyFlushSubphase(ZoneWorld.PhaseFlushBagsSerialize, bagsStart);
            }

            if (_store == null)
                return new ApplyOutcome(EconomyPersistCompletionKind.Written, null);
            long holdBackDeadline = Stopwatch.GetTimestamp()
                + (long)(Stopwatch.Frequency * TimeSpan.FromSeconds(120).TotalSeconds);
            while (HeldBack(work.BatchId) is { } blockedId)
            {
                if (Volatile.Read(ref _stopping) == 1)
                    return new ApplyOutcome(EconomyPersistCompletionKind.Failed, null);
                EconomyHoldBackReason reason;
                lock (_holdBack)
                    reason = _holdBackReason;
                if (reason == EconomyHoldBackReason.CommitFailed)
                {
                    _warn(
                        $"economy persist batch={work.BatchId} held back: batch={blockedId} failed and its bags are not restored yet");
                    return new ApplyOutcome(EconomyPersistCompletionKind.Failed, null);
                }

                if (_pending.TryGetValue(blockedId, out PendingBatch? blocked))
                {
                    blocked.Finished.Task.Wait(TimeSpan.FromMilliseconds(25));
                    continue;
                }

                ReleaseHoldBack(blockedId);

                if (Stopwatch.GetTimestamp() >= holdBackDeadline)
                {
                    _warn(
                        $"economy persist batch={work.BatchId} timed out waiting for superseded batch={blockedId} completion drain");
                    return new ApplyOutcome(EconomyPersistCompletionKind.Failed, null);
                }

                // Superseded batch drained; narrow hold-back window still blocks this id from writing. Restore and
                // retry on a later batch without lying to clients with economy_commit_failed (#1581 reconnect-storm).
                return new ApplyOutcome(EconomyPersistCompletionKind.HeldBackBehindSuperseded, null);
            }

            long commitStart = Stopwatch.GetTimestamp();
            _journal.CommitThrough(
                work.Batch.LedgerThrough,
                entries =>
                {
                    // Re-resolve immediately before the store write: a batch may have passed the first check then
                    // blocked (SQL, test gate, slow disk) while another session bumped the lease. One retry handles a
                    // store rejection after the unblock (#1116 relog handoff while a step batch was gated).
                    bool logoutHandoffOnBatch = LogoutSavePendingOnBatch(work.BatchId)
                        || (_pending.TryGetValue(work.BatchId, out PendingBatch? handoffPending)
                            && handoffPending.CharacterIds.Exists(id =>
                                EconomyEvictedHandoffCharacter?.Invoke(id) == true
                                || LogoutSavePendingForCharacter?.Invoke(id) == true));
                    for (int attempt = 0; attempt < (logoutHandoffOnBatch ? 2 : 1); attempt++)
                    {
                        try
                        {
                            IReadOnlyList<EconomyBagWrite> commitBags = ResolveBagsForApply(
                                work.BatchId,
                                work.Batch.Bags,
                                forceOfflineHandoff: logoutHandoffOnBatch);
                            IReadOnlyList<EconomyPetBagWrite> commitPetBags = ResolvePetBagsForApply(
                                work.BatchId,
                                work.Batch.PetBags,
                                forceOfflineHandoff: logoutHandoffOnBatch);
                            _store!.CommitEconomy(entries, commitBags, work.Batch.WorldState, commitPetBags);
                            SyncPetEconomyFlagsToBatch(work.Batch.PetBags, commitPetBags);
                            return;
                        }
                        catch (Exception ex) when (attempt == 0 && logoutHandoffOnBatch && IsEconomyFenceSuperseded(ex))
                        {
                        }
                    }
                });
            FineageTelemetry.PersistWriteMilliseconds.Record(
                Stopwatch.GetElapsedTime(commitStart).TotalMilliseconds,
                new KeyValuePair<string, object?>("kind", "economy_commit"));
            FineageTelemetry.EconomyPersistBatches.Add(1, new KeyValuePair<string, object?>("result", "written"));
            FineageTelemetry.PersistWriteMilliseconds.Record(
                Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                new KeyValuePair<string, object?>("kind", "economy"));
            return new ApplyOutcome(EconomyPersistCompletionKind.Written, null);
        }
        catch (EconomyFenceSupersededException ex)
        {
            // Journal rows stay buffered; later batches wait until abandonment drains (not economy_commit_failed).
            HoldBackAfter(work.BatchId, EconomyHoldBackReason.FenceSuperseded);
            FineageTelemetry.EconomyPersistBatches.Add(1,
                new KeyValuePair<string, object?>("result", "fence_superseded"));
            return new ApplyOutcome(EconomyPersistCompletionKind.FenceSuperseded, ex.CharacterIds);
        }
        catch (Exception ex)
        {
            HoldBackAfter(work.BatchId, EconomyHoldBackReason.CommitFailed);
            int? blame = BlameCharacterFromException(ex, work.Batch.Bags);
            _warn(
                $"economy persist failed batch={work.BatchId} bags={work.Batch.Bags.Count}" +
                (blame is { } id ? $" character={id}" : "") +
                $": {ex.GetType().Name}: {ex.Message}");
            FineageTelemetry.EconomyPersistFailures.Add(1, new KeyValuePair<string, object?>("reason", ex.GetType().Name));
            FineageTelemetry.LedgerFlushFailures.Add(1, new KeyValuePair<string, object?>("pending", 0));
            return new ApplyOutcome(EconomyPersistCompletionKind.Failed, null);
        }
    }

    bool LogoutSavePendingOnBatch(ulong batchId) =>
        _pending.TryGetValue(batchId, out PendingBatch? pending)
        && pending.CharacterIds.Exists(id => LogoutSavePendingForCharacter?.Invoke(id) == true);

    static bool IsEconomyFenceSuperseded(Exception ex) =>
        ex is EconomyFenceSupersededException
        || ex is TargetInvocationException { InnerException: EconomyFenceSupersededException };

    static int? BlameCharacterFromException(Exception ex, IReadOnlyList<EconomyBagWrite> bags)
    {
        if (ex is EconomyCharacterCommitException economy)
            return economy.CharacterId;
        return null;
    }

    readonly record struct ApplyOutcome(EconomyPersistCompletionKind Kind, IReadOnlyList<int>? SupersededCharacterIds);

    sealed class EconomyPersistWork
    {
        public ulong BatchId { get; init; }
        public required EconomyPersistBatch Batch { get; init; }
        public long EnqueuedAt { get; init; }
    }

    enum EconomyPersistCompletionKind
    {
        Written,
        Failed,
        FenceSuperseded,
        HeldBackBehindSuperseded,
    }

    readonly record struct EconomyPersistCompletion(
        ulong BatchId,
        EconomyPersistCompletionKind Kind,
        IReadOnlyList<int>? SupersededCharacterIds);

    sealed class PendingBatch(
        EconomyPersistBatch batch,
        int? discardWithoutPublish,
        List<ZoneCommandIngress.Applied>? heldReplies,
        List<int> characterIds)
    {
        public EconomyPersistBatch Batch { get; } = batch;
        public int? DiscardWithoutPublish { get; } = discardWithoutPublish;
        public List<ZoneCommandIngress.Applied>? HeldReplies { get; } = heldReplies;
        public List<int> CharacterIds { get; } = characterIds;

        /// <summary>Completed by <see cref="Finish"/> after the batch is published or restored.</summary>
        public TaskCompletionSource<bool> Finished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}

/// <summary>Immutable bag row data captured under the economy lock at steal time (#1576).</summary>
internal sealed class EconomyPersistBagSteal
{
    public List<InventoryStealRow> Inventories { get; } = [];
    public List<WarehouseStealRow> Warehouses { get; } = [];
    public List<FreightStealRow> Freight { get; } = [];
    public List<OfflineBagStealRow> OfflineBags { get; } = [];

    internal readonly record struct InventoryStealRow(
        int CharacterId,
        string Account,
        AccountSessionFence SessionFence,
        StoredItem[] Inventory);

    internal readonly record struct WarehouseStealRow(
        int CharacterId,
        string Account,
        AccountSessionFence SessionFence,
        StoredItem[] Warehouse);

    internal readonly record struct FreightStealRow(
        int CharacterId,
        string Account,
        AccountSessionFence SessionFence,
        StoredItem[] Freight);

    internal readonly record struct OfflineBagStealRow(
        string Account,
        int CharacterId,
        StoredItem[]? Inventory,
        StoredItem[]? Warehouse,
        StoredItem[]? Freight);
}

/// <summary>Dirty economy containers stolen from <see cref="ZoneWorld"/> for one durable commit.</summary>
internal sealed class EconomyPersistBatch
{
    public List<(int ObjectId, ZoneSession Session, PlayerInventory Inventory)> Inventories { get; } = [];
    public List<(int ObjectId, ZoneEntity Player)> Warehouses { get; } = [];
    public List<(int ObjectId, ZoneEntity Player)> Freight { get; } = [];
    public List<EconomyBagWrite> OfflineBags { get; } = [];
    public List<EconomyPetBagWrite> PetBags { get; } = [];
    public List<EconomyBagWrite> Bags { get; set; } = [];

    /// <summary>Row snapshots for <see cref="EconomyPersistService.MaterializeEconomyBags"/> on the worker.</summary>
    public EconomyPersistBagSteal? BagSteal { get; set; }

    /// <summary>
    /// The world subsystems saved since the last steal (#996), newest per system. They commit in this batch's
    /// transaction with its ledger rows and bags.
    /// </summary>
    public List<WorldStateDocument> WorldState { get; set; } = [];

    /// <summary>
    /// Ledger position when the bags were taken: the batch writes the journal rows up to here and no later one.
    /// A row after it belongs to a move whose bag is in a later batch (#955).
    /// </summary>
    public long LedgerThrough { get; set; } = long.MaxValue;

    /// <summary>
    /// Characters counted in the world's in-flight set when this batch was stolen; cleared when its publish or restore
    /// ends that (#1114).
    /// </summary>
    public List<int>? InFlightIds { get; set; }
}