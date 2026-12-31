using System.Diagnostics;
using Fineage.Accounts;
using Fineage.Protocol.Telemetry;

namespace Fineage.Zone.World;

/// <summary>
/// Background writer for non-economic character snapshots. The simulation thread enqueues an immutable
/// closure; this thread is the only one that calls <see cref="IAccountStore"/> for those snapshots.
/// </summary>
/// <remarks>
/// Policy, applied uniformly (not per call site):
/// <list type="bullet">
/// <item>One queue per (domain, owner id). Different kinds stay in enqueue order. A newer snapshot of the
/// same kind replaces an older one that has not started writing (coalesce). In-flight writes are not replaced.
/// Memory stays bounded: at most one pending snapshot per owner and kind, plus the one write in flight.</item>
/// <item>A failed write (thrown or <c>false</c>) stays pending and is retried with capped exponential backoff, except
/// when the account session fence was lost or superseded (SEC-4): those snapshots are dropped and logged once so a
/// disconnected character does not retry forever against a released lease.</item>
/// <item>Logout and shutdown call <see cref="RequestFlush"/> to skip backoff once on matching pending snapshots; the
/// persist thread performs the write and <see cref="WaitFlush"/> blocks only until those versioned targets land.
/// A failure there is logged with the id and the snapshot stays pending while the process is still up.</item>
/// <item>Currency, items, warehouse, freight and the economy ledger do not use this worker.</item>
/// </list>
/// </remarks>
sealed class CharacterPersistWorker
{
    public const int RetryBaseMs = 20;
    public const int RetryCapMs = 5_000;
    /// <summary>Worker shutdown flush budget; must stay below the hosted SIGTERM grace (45 s in deploy drills).</summary>
    public static readonly TimeSpan ShutdownFlushBudget = TimeSpan.FromSeconds(40);
    internal const string CharacterDomain = "character";
    internal const string PetDomain = "pet";

    readonly object _gate = new();
    readonly Dictionary<(string Domain, int OwnerId), List<PersistWork>> _pending = new();
    readonly Dictionary<(string Domain, int OwnerId), long> _ownerEpoch = new();
    readonly Dictionary<string, long> _domainEpoch = new();
    readonly IAccountStore? _store;
    readonly Action<string> _warn;
    readonly Action<string> _error;
    int _running;
    int _paused;
    int _inFlight;
    int _pendingCount;
    long _nextVersion = 1;
    Thread? _thread;
    PersistWork? _inFlightWork;
    readonly Dictionary<(string Domain, int OwnerId, string Kind), long> _landedVersions = new();
    long _nextFlushId;
    readonly Dictionary<long, FlushWait> _flushWaits = new();

    public CharacterPersistWorker(IAccountStore? store, Action<string>? warn = null, Action<string>? error = null)
    {
        _store = store;
        _warn = warn ?? ZoneLog.Warn;
        _error = error ?? ZoneLog.Error;
    }

    public bool IsRunning => Volatile.Read(ref _running) == 1;

    public int PendingCount
    {
        get
        {
            lock (_gate)
                return _pendingCount + _inFlight;
        }
    }

    /// <summary>Age of the oldest snapshot that has not landed, or 0 when nothing is pending.</summary>
    public double OldestAgeMilliseconds
    {
        get
        {
            lock (_gate)
            {
                long oldest = long.MaxValue;
                if (_inFlightWork != null)
                    oldest = _inFlightWork.EnqueuedAt;
                foreach (var queue in _pending.Values)
                {
                    foreach (var work in queue)
                    {
                        if (work.EnqueuedAt < oldest)
                            oldest = work.EnqueuedAt;
                    }
                }

                return oldest == long.MaxValue ? 0 : Stopwatch.GetElapsedTime(oldest).TotalMilliseconds;
            }
        }
    }

    public int LastWriterThreadId { get; private set; }

    public void Start()
    {
        FineageTelemetry.PersistPendingCount = () => PendingCount;
        FineageTelemetry.PersistOldestAgeMs = () => OldestAgeMilliseconds;
        if (_store == null)
            return;
        lock (_gate)
        {
            if (_running == 1)
                return;
            _running = 1;
            _thread = new Thread(Loop)
            {
                IsBackground = true,
                Name = "fineage-character-persist"
            };
            _thread.Start();
        }
    }

    /// <summary>
    /// Drains matching snapshots on the persist thread (skipping backoff once), then stops the worker.
    /// Anything still pending failed that write and is logged with its character ids.
    /// </summary>
    public void Stop()
    {
        PersistFlushHandle handle = RequestFlush(domain: null, ownerId: null);
        if (!WaitFlush(handle, ShutdownFlushBudget))
        {
            lock (_gate)
                LogUnsavedCharacterIdsLocked("persist shutdown timed out");
        }

        lock (_gate)
        {
            _running = 0;
            Monitor.PulseAll(_gate);
        }

        _thread?.Join(TimeSpan.FromSeconds(2));
        _thread = null;
        lock (_gate)
            LogLeftoversLocked("persist shutdown left snapshot");
    }

    /// <summary>
    /// Queues a version-targeted flush on the persist thread: matching pending snapshots skip their backoff once.
    /// <paramref name="domain"/> null matches every domain; <paramref name="ownerId"/> null matches every owner in that domain.
    /// </summary>
    public PersistFlushHandle RequestFlush(string? domain, int? ownerId)
    {
        lock (_gate)
        {
            long id = ++_nextFlushId;
            var targets = CollectFlushTargetsLocked(domain, ownerId);
            MarkFlushUrgentLocked(domain, ownerId);
            if (targets.Count == 0)
                return new PersistFlushHandle(id);
            _flushWaits[id] = new FlushWait(id, targets);
            Monitor.PulseAll(_gate);
            return new PersistFlushHandle(id);
        }
    }

    /// <summary>
    /// Waits until every snapshot targeted by <see cref="RequestFlush"/> has landed on the store (or been dropped).
    /// False when the budget expires or a targeted snapshot failed and remains pending.
    /// </summary>
    public bool WaitFlush(PersistFlushHandle handle, TimeSpan budget)
    {
        long deadline = Stopwatch.GetTimestamp() + (long)(budget.TotalSeconds * Stopwatch.Frequency);
        lock (_gate)
        {
            while (true)
            {
                if (!_flushWaits.TryGetValue(handle.Id, out FlushWait? wait))
                    return true;
                if (IsFlushSatisfiedLocked(wait))
                {
                    _flushWaits.Remove(handle.Id);
                    return !wait.Failed;
                }

                if (wait.Failed)
                    return false;
                if (Stopwatch.GetTimestamp() >= deadline)
                    return false;
                Monitor.Wait(_gate, WaitMillisecondsUntil(deadline));
            }
        }
    }

    public readonly struct PersistFlushHandle(long id)
    {
        internal long Id { get; } = id;
    }

    sealed class FlushWait(long id, List<FlushTarget> targets)
    {
        public long Id { get; } = id;
        public List<FlushTarget> Targets { get; } = targets;
        public bool Failed { get; set; }
    }

    readonly struct FlushTarget(string domain, int ownerId, string kind, long targetVersion)
    {
        public string Domain { get; } = domain;
        public int OwnerId { get; } = ownerId;
        public string Kind { get; } = kind;
        public long TargetVersion { get; } = targetVersion;
    }

    public void Enqueue(
        string domain,
        int ownerId,
        string kind,
        string account,
        AccountSessionFence fence,
        Func<IAccountStore, AccountSessionFence, bool> apply)
    {
        ArgumentException.ThrowIfNullOrEmpty(domain);
        ArgumentException.ThrowIfNullOrEmpty(kind);
        ArgumentNullException.ThrowIfNull(apply);
        var work = new PersistWork(domain, ownerId, kind, account ?? "", fence, apply);
        lock (_gate)
        {
            work.Version = _nextVersion++;
            work.EnqueuedAt = Stopwatch.GetTimestamp();
            var key = (domain, ownerId);
            if (!_pending.TryGetValue(key, out var queue))
            {
                queue = [];
                _pending.Add(key, queue);
            }

            int removed = 0;
            for (int i = queue.Count - 1; i >= 0; i--)
            {
                if (queue[i].Kind == kind)
                {
                    queue.RemoveAt(i);
                    removed++;
                    _pendingCount--;
                }
            }

            queue.Add(work);
            _pendingCount++;
            if (removed > 0)
                FineageTelemetry.PersistSnapshots.Add(removed, Result("coalesced"));
            Monitor.PulseAll(_gate);
        }
    }

    internal void Pause() => Interlocked.Exchange(ref _paused, 1);

    internal void Resume()
    {
        Interlocked.Exchange(ref _paused, 0);
        lock (_gate)
            Monitor.PulseAll(_gate);
    }

    public bool Drain(TimeSpan budget)
    {
        long deadline = Stopwatch.GetTimestamp() + (long)(budget.TotalSeconds * Stopwatch.Frequency);
        lock (_gate)
        {
            while (_pendingCount > 0 || _inFlight > 0)
            {
                if (Stopwatch.GetTimestamp() >= deadline)
                {
                    LogLeftoversLocked("persist drain timed out");
                    return false;
                }

                Monitor.Wait(_gate, 50);
            }
        }

        return true;
    }

    /// <summary>Blocks until every queued snapshot in <paramref name="domain"/> has been written.</summary>
    public bool DrainDomain(string domain, TimeSpan budget)
    {
        ArgumentException.ThrowIfNullOrEmpty(domain);
        long deadline = Stopwatch.GetTimestamp() + (long)(budget.TotalSeconds * Stopwatch.Frequency);
        lock (_gate)
        {
            while (DomainBusyLocked(domain))
            {
                if (Stopwatch.GetTimestamp() >= deadline)
                {
                    _warn($"persist drain timed out domain={domain} pending={_pendingCount} inflight={_inFlight}");
                    return false;
                }

                Monitor.Wait(_gate, 50);
            }
        }

        return true;
    }

    /// <summary>How many of this owner's snapshots have been written.</summary>
    public long OwnerEpoch(string domain, int ownerId)
    {
        lock (_gate)
            return _ownerEpoch.GetValueOrDefault((domain, ownerId));
    }

    /// <summary>How many snapshots in <paramref name="domain"/> have finished.</summary>
    public long DomainEpoch(string domain)
    {
        lock (_gate)
            return _domainEpoch.GetValueOrDefault(domain);
    }

    public bool HasPending(string domain, int ownerId)
    {
        lock (_gate)
            return OwnerPendingLocked((domain, ownerId)) || InFlightIs((domain, ownerId));
    }

    public bool HasPendingDomain(string domain)
    {
        lock (_gate)
            return DomainBusyLocked(domain);
    }

    /// <summary>Blocks until this owner's queued snapshots have been written. Used before a reload of that character.</summary>
    public bool DrainOwner(string domain, int ownerId, TimeSpan budget)
    {
        long deadline = Stopwatch.GetTimestamp() + (long)(budget.TotalSeconds * Stopwatch.Frequency);
        var key = (domain, ownerId);
        lock (_gate)
        {
            while (OwnerPendingLocked(key) || InFlightIs(key))
            {
                if (Stopwatch.GetTimestamp() >= deadline)
                {
                    _warn(
                        $"persist drain timed out domain={domain} owner={ownerId} pending={_pendingCount} inflight={_inFlight}");
                    return false;
                }

                Monitor.Wait(_gate, 50);
            }
        }

        return true;
    }

    void Loop()
    {
        while (true)
        {
            PersistWork? work = null;
            lock (_gate)
            {
                while (Volatile.Read(ref _paused) == 1 && _running == 1)
                    Monitor.Wait(_gate, 50);
                if (_running == 0)
                    break;

                work = TakeReadyLocked(out int waitMs);
                if (work == null)
                {
                    Monitor.Wait(_gate, waitMs);
                    continue;
                }

                _inFlight++;
                _inFlightWork = work;
            }

            bool landed = false;
            try
            {
                landed = ApplyOnce(work);
                if (landed)
                {
                    lock (_gate)
                        RecordLandedLocked(work);
                }
                else
                    RequeueFront(work);
            }
            finally
            {
                lock (_gate)
                {
                    _inFlight--;
                    _inFlightWork = null;
                    Monitor.PulseAll(_gate);
                }
            }
        }
    }

    PersistWork? TakeReadyLocked(out int waitMs)
    {
        long now = Stopwatch.GetTimestamp();
        (string Domain, int OwnerId) bestKey = default;
        PersistWork? best = null;
        long soonest = long.MaxValue;
        foreach (var (key, queue) in _pending)
        {
            if (queue.Count == 0)
                continue;
            var head = queue[0];
            if (head.NotBefore > now && !head.SkipBackoffOnce)
            {
                if (head.NotBefore < soonest)
                    soonest = head.NotBefore;
                continue;
            }

            if (best == null || head.Version < best.Version)
            {
                best = head;
                bestKey = key;
            }
        }

        if (best == null)
        {
            waitMs = soonest == long.MaxValue ? 250 : WaitMilliseconds(soonest);
            return null;
        }

        waitMs = 0;
        var queueOf = _pending[bestKey];
        queueOf.RemoveAt(0);
        best.SkipBackoffOnce = false;
        _pendingCount--;
        if (queueOf.Count == 0)
            _pending.Remove(bestKey);
        return best;
    }

    bool ApplyOnce(PersistWork work)
    {
        if (_store == null)
            return false;
        work.Attempts++;
        try
        {
            long started = Stopwatch.GetTimestamp();
            LastWriterThreadId = Environment.CurrentManagedThreadId;
            (AccountSessionFence fence, bool superseded) = ResolveSnapshotFence(work);
            if (superseded)
            {
                LogFenceDropped(work, "session superseded");
                return true;
            }

            bool accepted = work.Apply(_store, fence);
            if (!accepted && fence.IsValid)
            {
                (AccountSessionFence offline, bool offlineSuperseded) = ResolveSnapshotFence(work, allowOffline: true);
                if (offlineSuperseded)
                {
                    LogFenceDropped(work, "session superseded");
                    return true;
                }

                if (!offline.Equals(fence))
                    accepted = work.Apply(_store, offline);
            }

            FineageTelemetry.PersistWriteMilliseconds.Record(
                Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                new KeyValuePair<string, object?>("kind", "snapshot"));
            if (!accepted)
            {
                if (IsLikelyFenceRejection(work, fence))
                {
                    LogFenceDropped(work, "session lease lost");
                    return true;
                }

                LogFailure(work, "store returned false");
                return false;
            }

            FineageTelemetry.PersistSnapshots.Add(1, Result("written"));
            return true;
        }
        catch (Exception ex)
        {
            LogFailure(work, $"{ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    /// <summary>Drops every pending snapshot for this owner (logout evict / superseded session).</summary>
    public void CancelOwner(string domain, int ownerId, string reason)
    {
        ArgumentException.ThrowIfNullOrEmpty(domain);
        if (ownerId <= 0)
            return;
        lock (_gate)
        {
            var key = (domain, ownerId);
            if (!_pending.TryGetValue(key, out var queue))
                return;
            foreach (var work in queue)
                _warn(
                    $"persist snapshot dropped domain={work.Domain} character={work.OwnerId} kind={work.Kind} reason={reason}");
            _pendingCount -= queue.Count;
            _pending.Remove(key);
            Monitor.PulseAll(_gate);
        }
    }

    (AccountSessionFence Fence, bool Superseded) ResolveSnapshotFence(PersistWork work, bool allowOffline = false)
    {
        if (_store == null)
            return (work.Fence, false);
        var outcome = AccountSessionFenceForPersist.ResolveCharacterSnapshot(
            _store, work.Account, work.OwnerId, work.Fence, allowOffline);
        return outcome.Status switch
        {
            AccountSessionFencePersistStatus.Superseded => (default, true),
            AccountSessionFencePersistStatus.Offline => (default, false),
            AccountSessionFencePersistStatus.Ready => (outcome.Fence, false),
            _ => throw new InvalidOperationException($"unknown fence persist status {outcome.Status}"),
        };
    }

    bool IsLikelyFenceRejection(PersistWork work, AccountSessionFence attempted)
    {
        if (_store == null)
            return true;
        if (attempted.IsValid && _store.TryRefreshAccountSessionLease(work.Account, attempted))
            return false;
        if (_store.TryGetActiveSessionFence(work.Account, work.OwnerId, out AccountSessionFence active) && active.IsValid)
            return active.SessionId != attempted.SessionId || active.Generation != attempted.Generation;
        return !attempted.IsValid || !_store.TryGetActiveSessionFence(work.Account, work.OwnerId, out _);
    }

    void LogFenceDropped(PersistWork work, string reason) =>
        _warn(
            $"persist snapshot dropped domain={work.Domain} character={work.OwnerId} kind={work.Kind} attempt={work.Attempts} reason={reason}");

    void RequeueFront(PersistWork work)
    {
        int delay = RetryDelayMs(work.Attempts);
        lock (_gate)
        {
            NoteFlushFailureLocked(work);
            if (QueueHasNewerLocked(work))
            {
                _warn(
                    $"persist snapshot coalesced after failure domain={work.Domain} character={work.OwnerId} kind={work.Kind} attempt={work.Attempts}");
                FineageTelemetry.PersistSnapshots.Add(1, Result("coalesced"));
                return;
            }

            work.NotBefore = Stopwatch.GetTimestamp() + (long)(delay / 1000d * Stopwatch.Frequency);
            var key = (work.Domain, work.OwnerId);
            if (!_pending.TryGetValue(key, out var queue))
            {
                queue = [];
                _pending.Add(key, queue);
            }

            queue.Insert(0, work);
            _pendingCount++;
            Monitor.PulseAll(_gate);
        }
    }

    bool QueueHasNewerLocked(PersistWork work)
    {
        if (!_pending.TryGetValue((work.Domain, work.OwnerId), out var queue))
            return false;
        foreach (var queued in queue)
        {
            if (queued.Kind == work.Kind && queued.Version > work.Version)
                return true;
        }

        return false;
    }

    static int RetryDelayMs(int attempts)
    {
        int shift = Math.Min(Math.Max(attempts - 1, 0), 16);
        long delay = (long)RetryBaseMs << shift;
        return delay > RetryCapMs ? RetryCapMs : (int)delay;
    }

    static int WaitMilliseconds(long notBefore)
    {
        double ms = -Stopwatch.GetElapsedTime(notBefore).TotalMilliseconds;
        if (ms < 1)
            return 1;
        if (ms > 250)
            return 250;
        return (int)ms;
    }

    static int WaitMillisecondsUntil(long deadlineTimestamp)
    {
        double ms = -Stopwatch.GetElapsedTime(deadlineTimestamp).TotalMilliseconds;
        if (ms < 1)
            return 1;
        if (ms > 250)
            return 250;
        return (int)ms;
    }

    List<FlushTarget> CollectFlushTargetsLocked(string? domain, int? ownerId)
    {
        var perKind = new Dictionary<(string Domain, int OwnerId, string Kind), long>();
        if (_inFlightWork != null && InFlightMatches(domain, ownerId))
        {
            var work = _inFlightWork;
            var key = (work.Domain, work.OwnerId, work.Kind);
            perKind[key] = work.Version;
        }

        foreach (var (ownerKey, queue) in _pending)
        {
            if (domain != null && ownerKey.Domain != domain)
                continue;
            if (ownerId != null && ownerKey.OwnerId != ownerId)
                continue;
            foreach (var work in queue)
            {
                var key = (work.Domain, work.OwnerId, work.Kind);
                perKind[key] = Math.Max(perKind.GetValueOrDefault(key), work.Version);
            }
        }

        var targets = new List<FlushTarget>(perKind.Count);
        foreach (var ((d, o, kind), version) in perKind)
            targets.Add(new FlushTarget(d, o, kind, version));
        return targets;
    }

    void MarkFlushUrgentLocked(string? domain, int? ownerId)
    {
        foreach (var (key, queue) in _pending)
        {
            if (domain != null && key.Domain != domain)
                continue;
            if (ownerId != null && key.OwnerId != ownerId)
                continue;
            foreach (var work in queue)
            {
                work.SkipBackoffOnce = true;
                work.NotBefore = 0;
            }
        }
    }

    bool IsFlushSatisfiedLocked(FlushWait wait)
    {
        foreach (var target in wait.Targets)
        {
            var key = (target.Domain, target.OwnerId, target.Kind);
            if (_landedVersions.GetValueOrDefault(key) < target.TargetVersion)
                return false;
        }

        return true;
    }

    void RecordLandedLocked(PersistWork work)
    {
        var key = (work.Domain, work.OwnerId, work.Kind);
        _landedVersions[key] = Math.Max(_landedVersions.GetValueOrDefault(key), work.Version);
        NoteEpochLocked(work);
        TryCompleteFlushesLocked();
    }

    void TryCompleteFlushesLocked()
    {
        bool pulsed = false;
        foreach (var id in _flushWaits.Keys.ToList())
        {
            if (!_flushWaits.TryGetValue(id, out FlushWait? wait))
                continue;
            if (!IsFlushSatisfiedLocked(wait))
                continue;
            _flushWaits.Remove(id);
            pulsed = true;
        }

        if (pulsed)
            Monitor.PulseAll(_gate);
    }

    void NoteFlushFailureLocked(PersistWork work)
    {
        bool pulsed = false;
        foreach (var wait in _flushWaits.Values)
        {
            foreach (var target in wait.Targets)
            {
                if (target.Domain == work.Domain && target.OwnerId == work.OwnerId && target.Kind == work.Kind
                    && target.TargetVersion == work.Version)
                {
                    wait.Failed = true;
                    pulsed = true;
                    break;
                }
            }
        }

        if (pulsed)
            Monitor.PulseAll(_gate);
    }

    void LogUnsavedCharacterIdsLocked(string reason)
    {
        var characters = new SortedSet<int>();
        foreach (var (key, queue) in _pending)
        {
            if (queue.Count > 0)
                characters.Add(key.OwnerId);
        }

        if (_inFlightWork != null)
            characters.Add(_inFlightWork.OwnerId);
        if (characters.Count == 0)
            return;
        _error($"{reason} characters=[{string.Join(',', characters)}]");
    }

    void LogFailure(PersistWork work, string reason) =>
        _error(
            $"persist snapshot failed domain={work.Domain} character={work.OwnerId} kind={work.Kind} attempt={work.Attempts}: {reason}");

    bool HasNewerSameKind(PersistWork work)
    {
        lock (_gate)
        {
            if (!_pending.TryGetValue((work.Domain, work.OwnerId), out var queue))
                return false;
            foreach (var queued in queue)
            {
                if (queued.Kind == work.Kind && queued.Version > work.Version)
                    return true;
            }

            return false;
        }
    }

    bool OwnerPendingLocked((string Domain, int OwnerId) key) =>
        _pending.TryGetValue(key, out var queue) && queue.Count > 0;

    bool DomainBusyLocked(string domain)
    {
        if (_inFlightWork != null && _inFlightWork.Domain == domain)
            return true;
        foreach (var (key, queue) in _pending)
        {
            if (key.Domain == domain && queue.Count > 0)
                return true;
        }

        return false;
    }

    void NoteEpochLocked(PersistWork work)
    {
        var key = (work.Domain, work.OwnerId);
        _ownerEpoch[key] = _ownerEpoch.GetValueOrDefault(key) + 1;
        _domainEpoch[work.Domain] = _domainEpoch.GetValueOrDefault(work.Domain) + 1;
    }

    bool InFlightIs((string Domain, int OwnerId) key) =>
        _inFlightWork != null && _inFlightWork.Domain == key.Domain && _inFlightWork.OwnerId == key.OwnerId;

    bool InFlightMatches(string? domain, int? ownerId)
    {
        var work = _inFlightWork;
        if (work == null)
            return false;
        if (domain != null && work.Domain != domain)
            return false;
        return ownerId == null || work.OwnerId == ownerId;
    }

    List<PersistWork> StealMatchingLocked(string? domain, int? ownerId)
    {
        var batch = new List<PersistWork>();
        var empty = new List<(string Domain, int OwnerId)>();
        foreach (var (key, queue) in _pending)
        {
            if (domain != null && key.Domain != domain)
                continue;
            if (ownerId != null && key.OwnerId != ownerId)
                continue;
            for (int i = queue.Count - 1; i >= 0; i--)
            {
                batch.Add(queue[i]);
                queue.RemoveAt(i);
                _pendingCount--;
            }

            if (queue.Count == 0)
                empty.Add(key);
        }

        foreach (var key in empty)
            _pending.Remove(key);
        batch.Sort(static (a, b) => a.Version.CompareTo(b.Version));
        return batch;
    }

    void LogLeftoversLocked(string reason)
    {
        foreach (var (key, queue) in _pending)
        {
            foreach (var work in queue)
                _error(
                    $"{reason} domain={key.Domain} character={key.OwnerId} kind={work.Kind} attempt={work.Attempts}");
        }

        if (_inFlightWork != null)
            _error(
                $"{reason} in-flight domain={_inFlightWork.Domain} character={_inFlightWork.OwnerId} kind={_inFlightWork.Kind} attempt={_inFlightWork.Attempts}");
    }

    static KeyValuePair<string, object?> Result(string result) => new("result", result);

    sealed class PersistWork(
        string domain,
        int ownerId,
        string kind,
        string account,
        AccountSessionFence fence,
        Func<IAccountStore, AccountSessionFence, bool> apply)
    {
        public string Domain { get; } = domain;
        public int OwnerId { get; } = ownerId;
        public string Kind { get; } = kind;
        public string Account { get; } = account;
        public AccountSessionFence Fence { get; } = fence;
        public long Version { get; set; }
        public int Attempts { get; set; }
        public long EnqueuedAt { get; set; }
        public long NotBefore { get; set; }
        public bool SkipBackoffOnce { get; set; }
        public Func<IAccountStore, AccountSessionFence, bool> Apply { get; } = apply;
    }
}
