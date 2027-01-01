using System.Diagnostics;
using Fineage.Accounts;
using Fineage.Protocol.Telemetry;

namespace Fineage.Zone.World;

/// <summary>
/// Background writer for castle siege, manor, contestable clan halls, and clan rows. The simulation thread
/// enqueues immutable snapshots; this thread is the only one that calls <see cref="IAccountStore"/> for them.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>One global FIFO queue. Cross-kind order matches enqueue order (manor then siege stays that way).</item>
/// <item>Consecutive entries with the same coalesce key replace the previous one that has not started writing.</item>
/// <item>Failed writes retry with capped exponential backoff; shutdown uses <see cref="RequestFlush"/> to skip backoff once.</item>
/// </list>
/// </remarks>
sealed class ClanWorldPersistWorker
{
    public const int RetryBaseMs = 20;
    public const int RetryCapMs = 5_000;
    public static readonly TimeSpan ShutdownFlushBudget = CharacterPersistWorker.ShutdownFlushBudget;

    internal const string SiegeCoalesceKey = "siege";
    internal const string ManorCoalesceKey = "manor";
    internal const string ChSiegeCoalesceKey = "ch-siege";

    internal static string ClanCoalesceKey(int clanId) => $"clan:{clanId}";

    readonly object _gate = new();
    readonly List<PersistWork> _pending = [];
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
    readonly Dictionary<string, long> _landedVersions = new(StringComparer.Ordinal);
    long _nextFlushId;
    readonly Dictionary<long, FlushWait> _flushWaits = new();

    public ClanWorldPersistWorker(IAccountStore? store, Action<string>? warn = null, Action<string>? error = null)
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

    public double OldestAgeMilliseconds
    {
        get
        {
            lock (_gate)
            {
                long oldest = long.MaxValue;
                if (_inFlightWork != null)
                    oldest = _inFlightWork.EnqueuedAt;
                foreach (var work in _pending)
                {
                    if (work.EnqueuedAt < oldest)
                        oldest = work.EnqueuedAt;
                }

                return oldest == long.MaxValue ? 0 : Stopwatch.GetElapsedTime(oldest).TotalMilliseconds;
            }
        }
    }

    public int LastWriterThreadId { get; private set; }

    public void Start()
    {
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
                Name = "fineage-clan-world-persist",
            };
            _thread.Start();
        }
    }

    public void Stop()
    {
        PersistFlushHandle handle = RequestFlush();
        if (!WaitFlush(handle, ShutdownFlushBudget))
        {
            lock (_gate)
                LogUnsavedKeysLocked("clan-world persist shutdown timed out");
        }

        lock (_gate)
        {
            _running = 0;
            Monitor.PulseAll(_gate);
        }

        _thread?.Join(TimeSpan.FromSeconds(2));
        _thread = null;
        lock (_gate)
            LogLeftoversLocked("clan-world persist shutdown left snapshot");
    }

    public PersistFlushHandle RequestFlush()
    {
        lock (_gate)
        {
            long id = ++_nextFlushId;
            var targets = CollectFlushTargetsLocked();
            MarkFlushUrgentLocked();
            if (targets.Count == 0)
                return new PersistFlushHandle(id);
            _flushWaits[id] = new FlushWait(id, targets);
            Monitor.PulseAll(_gate);
            return new PersistFlushHandle(id);
        }
    }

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

    readonly struct FlushTarget(string coalesceKey, long targetVersion)
    {
        public string CoalesceKey { get; } = coalesceKey;
        public long TargetVersion { get; } = targetVersion;
    }

    /// <summary>Enqueue or inline when the worker is not running (tests, tools).</summary>
    public bool TryEnqueue(PersistWork work)
    {
        ArgumentNullException.ThrowIfNull(work);
        if (_store == null)
            return true;
        if (!IsRunning)
            return ApplyOnce(work);

        lock (_gate)
        {
            work.Version = _nextVersion++;
            work.EnqueuedAt = Stopwatch.GetTimestamp();
            CoalesceTailLocked(work);
            _pending.Add(work);
            _pendingCount++;
            Monitor.PulseAll(_gate);
        }

        return true;
    }

    void CoalesceTailLocked(PersistWork work)
    {
        if (_pending.Count == 0)
            return;
        var tail = _pending[^1];
        if (tail.CoalesceKey != work.CoalesceKey)
            return;
        _pending.RemoveAt(_pending.Count - 1);
        _pendingCount--;
        FineageTelemetry.PersistSnapshots.Add(1, Result("coalesced"));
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
                    LogLeftoversLocked("clan-world persist drain timed out");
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

            try
            {
                if (ApplyOnce(work))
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
        if (_pending.Count == 0)
        {
            waitMs = 250;
            return null;
        }

        long now = Stopwatch.GetTimestamp();
        var head = _pending[0];
        if (head.NotBefore > now && !head.SkipBackoffOnce)
        {
            waitMs = WaitMilliseconds(head.NotBefore);
            return null;
        }

        waitMs = 0;
        _pending.RemoveAt(0);
        head.SkipBackoffOnce = false;
        _pendingCount--;
        return head;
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
            bool accepted = work.Apply(_store);
            FineageTelemetry.PersistWriteMilliseconds.Record(
                Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                new KeyValuePair<string, object?>("kind", work.TelemetryKind));
            if (!accepted)
            {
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

    void RequeueFront(PersistWork work)
    {
        int delay = RetryDelayMs(work.Attempts);
        lock (_gate)
        {
            NoteFlushFailureLocked(work);
            if (HasNewerSameKeyLocked(work))
            {
                _warn(
                    $"clan-world persist coalesced after failure key={work.CoalesceKey} kind={work.KindLabel} attempt={work.Attempts}");
                FineageTelemetry.PersistSnapshots.Add(1, Result("coalesced"));
                return;
            }

            work.NotBefore = Stopwatch.GetTimestamp() + (long)(delay / 1000d * Stopwatch.Frequency);
            _pending.Insert(0, work);
            _pendingCount++;
            Monitor.PulseAll(_gate);
        }
    }

    bool HasNewerSameKeyLocked(PersistWork work)
    {
        foreach (var queued in _pending)
        {
            if (queued.CoalesceKey == work.CoalesceKey && queued.Version > work.Version)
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

    List<FlushTarget> CollectFlushTargetsLocked()
    {
        var perKey = new Dictionary<string, long>(StringComparer.Ordinal);
        if (_inFlightWork != null)
            perKey[_inFlightWork.CoalesceKey] = _inFlightWork.Version;
        foreach (var work in _pending)
            perKey[work.CoalesceKey] = Math.Max(perKey.GetValueOrDefault(work.CoalesceKey), work.Version);

        var targets = new List<FlushTarget>(perKey.Count);
        foreach (var (key, version) in perKey)
            targets.Add(new FlushTarget(key, version));
        return targets;
    }

    void MarkFlushUrgentLocked()
    {
        foreach (var work in _pending)
        {
            work.SkipBackoffOnce = true;
            work.NotBefore = 0;
        }
    }

    bool IsFlushSatisfiedLocked(FlushWait wait)
    {
        foreach (var target in wait.Targets)
        {
            if (_landedVersions.GetValueOrDefault(target.CoalesceKey) < target.TargetVersion)
                return false;
        }

        return true;
    }

    void RecordLandedLocked(PersistWork work)
    {
        _landedVersions[work.CoalesceKey] = Math.Max(_landedVersions.GetValueOrDefault(work.CoalesceKey), work.Version);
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
                if (target.CoalesceKey == work.CoalesceKey && target.TargetVersion == work.Version)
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

    void LogUnsavedKeysLocked(string reason)
    {
        var keys = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var work in _pending)
            keys.Add(work.CoalesceKey);
        if (_inFlightWork != null)
            keys.Add(_inFlightWork.CoalesceKey);
        if (keys.Count == 0)
            return;
        _error($"{reason} keys=[{string.Join(',', keys)}]");
    }

    void LogFailure(PersistWork work, string reason) =>
        _error(
            $"clan-world persist failed key={work.CoalesceKey} kind={work.KindLabel} attempt={work.Attempts}: {reason}");

    void LogLeftoversLocked(string reason)
    {
        foreach (var work in _pending)
            _error($"{reason} key={work.CoalesceKey} kind={work.KindLabel} attempt={work.Attempts}");
        if (_inFlightWork != null)
            _error(
                $"{reason} in-flight key={_inFlightWork.CoalesceKey} kind={_inFlightWork.KindLabel} attempt={_inFlightWork.Attempts}");
    }

    static KeyValuePair<string, object?> Result(string result) => new("result", result);

    internal sealed class PersistWork(
        string coalesceKey,
        string kindLabel,
        string telemetryKind,
        Func<IAccountStore, bool> apply)
    {
        public string CoalesceKey { get; } = coalesceKey;
        public string KindLabel { get; } = kindLabel;
        public string TelemetryKind { get; } = telemetryKind;
        public long Version { get; set; }
        public int Attempts { get; set; }
        public long EnqueuedAt { get; set; }
        public long NotBefore { get; set; }
        public bool SkipBackoffOnce { get; set; }
        public Func<IAccountStore, bool> Apply { get; } = apply;
    }
}