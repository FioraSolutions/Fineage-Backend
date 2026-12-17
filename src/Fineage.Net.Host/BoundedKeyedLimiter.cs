using System.Collections.Generic;

namespace Fineage.Net.Host;

/// <summary>
/// Thread-safe bounded keyed store shared by occupancy limits (TCP admission) and fixed-window event limits
/// (HTTP and login throttling). Keys are evicted on release or when their window expires.
/// </summary>
public sealed class BoundedKeyedLimiter
{
    readonly int _capacity;
    readonly object _sync = new();
    readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    readonly Dictionary<string, WindowEntry> _windows = new(StringComparer.Ordinal);

    public BoundedKeyedLimiter(int capacity)
    {
        if (capacity < 1)
            throw new ArgumentOutOfRangeException(nameof(capacity));
        _capacity = capacity;
    }

    /// <summary>How many keys currently have non-zero occupancy.</summary>
    public int KeyCount
    {
        get
        {
            lock (_sync)
                return _entries.Count + _windows.Count;
        }
    }

    /// <summary>
    /// Records one event in a fixed time window for <paramref name="key"/> when the count is strictly below
    /// <paramref name="limit"/>. Uses <paramref name="time"/> for the window clock.
    /// </summary>
    public readonly record struct WindowLimit(string Key, int Limit);

    /// <summary>Increments every limit or rolls back when any key is over its cap.</summary>
    public bool TryConsumeAll(TimeProvider time, ReadOnlySpan<WindowLimit> limits, TimeSpan window)
    {
        ArgumentNullException.ThrowIfNull(time);
        if (limits.Length == 0)
            throw new ArgumentException("bounded_keyed_limiter_empty_limits", nameof(limits));
        if (window <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(window));

        long windowMs = (long)window.TotalMilliseconds;
        WindowLimit[] merged = MergeLimits(limits);

        long nowMs = time.GetUtcNow().ToUnixTimeMilliseconds();

        lock (_sync)
        {
            EvictExpiredWindows(nowMs);
            var protectedKeys = new HashSet<string>(merged.Length, StringComparer.Ordinal);
            var plans = new WindowPlan[merged.Length];
            int newKeysNeeded = 0;
            for (int i = 0; i < merged.Length; i++)
            {
                WindowLimit rule = merged[i];
                protectedKeys.Add(rule.Key);
                if (!_windows.TryGetValue(rule.Key, out WindowEntry? entry))
                {
                    newKeysNeeded++;
                    plans[i] = new WindowPlan(rule.Key, nowMs, 1, windowMs, IsNewKey: true);
                    continue;
                }

                long start = entry.WindowStartMs;
                int count = entry.Count;
                long durationMs = entry.WindowDurationMs;
                if (nowMs - start >= durationMs)
                {
                    start = nowMs;
                    count = 1;
                    durationMs = windowMs;
                }
                else if (count >= rule.Limit)
                {
                    return false;
                }
                else
                {
                    count++;
                }

                plans[i] = new WindowPlan(rule.Key, start, count, durationMs, IsNewKey: false);
            }

            if (_entries.Count + _windows.Count + newKeysNeeded > _capacity
                && !EnsureWindowCapacity(protectedKeys, nowMs))
            {
                return false;
            }

            if (_entries.Count + _windows.Count + newKeysNeeded > _capacity)
                return false;

            for (int i = 0; i < plans.Length; i++)
            {
                WindowPlan plan = plans[i];
                if (plan.IsNewKey || !_windows.ContainsKey(plan.Key))
                {
                    _windows[plan.Key] = new WindowEntry(plan.WindowStartMs, plan.Count, plan.WindowDurationMs);
                    continue;
                }

                WindowEntry live = _windows[plan.Key];
                live.WindowStartMs = plan.WindowStartMs;
                live.Count = plan.Count;
                live.WindowDurationMs = plan.WindowDurationMs;
            }

            return true;
        }
    }

    static WindowLimit[] MergeLimits(ReadOnlySpan<WindowLimit> limits)
    {
        var map = new Dictionary<string, int>(limits.Length, StringComparer.Ordinal);
        for (int i = 0; i < limits.Length; i++)
        {
            WindowLimit rule = limits[i];
            if (string.IsNullOrEmpty(rule.Key))
                throw new ArgumentException("bounded_keyed_limiter_empty_key", nameof(limits));
            if (rule.Limit < 1)
                throw new ArgumentOutOfRangeException(nameof(limits));

            if (map.TryGetValue(rule.Key, out int existing))
                map[rule.Key] = Math.Min(existing, rule.Limit);
            else
                map[rule.Key] = rule.Limit;
        }

        var merged = new WindowLimit[map.Count];
        int n = 0;
        foreach (KeyValuePair<string, int> pair in map)
        {
            merged[n++] = new WindowLimit(pair.Key, pair.Value);
        }

        return merged;
    }

    readonly record struct WindowPlan(string Key, long WindowStartMs, int Count, long WindowDurationMs, bool IsNewKey);

    public bool TryConsume(TimeProvider time, string key, int limit, TimeSpan window)
    {
        ArgumentNullException.ThrowIfNull(time);
        if (string.IsNullOrEmpty(key))
            throw new ArgumentException("bounded_keyed_limiter_empty_key", nameof(key));
        if (limit < 1)
            throw new ArgumentOutOfRangeException(nameof(limit));
        if (window <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(window));

        long nowMs = time.GetUtcNow().ToUnixTimeMilliseconds();
        long windowMs = (long)window.TotalMilliseconds;

        lock (_sync)
        {
            EvictExpiredWindows(nowMs);
            if (!_windows.TryGetValue(key, out WindowEntry? entry))
            {
                var protectedKeys = new HashSet<string>(StringComparer.Ordinal) { key };
                if (!EnsureWindowCapacity(protectedKeys, nowMs))
                    return false;
                _windows[key] = new WindowEntry(nowMs, 1, windowMs);
                return true;
            }

            if (nowMs - entry.WindowStartMs >= entry.WindowDurationMs)
            {
                entry.WindowStartMs = nowMs;
                entry.WindowDurationMs = windowMs;
                entry.Count = 1;
                return true;
            }

            if (entry.Count >= limit)
                return false;

            entry.Count++;
            return true;
        }
    }

    /// <summary>
    /// Increments occupancy for <paramref name="key"/> when it is strictly below <paramref name="limit"/>.
    /// Returns a lease that must be disposed to release the slot.
    /// </summary>
    public BoundedKeyedLimiterLease? TryAcquire(string key, int limit)
    {
        if (string.IsNullOrEmpty(key))
            throw new ArgumentException("bounded_keyed_limiter_empty_key", nameof(key));
        if (limit < 1)
            throw new ArgumentOutOfRangeException(nameof(limit));

        lock (_sync)
        {
            if (!_entries.TryGetValue(key, out Entry? entry))
            {
                if (_entries.Count + _windows.Count >= _capacity)
                    return null;
                entry = new Entry();
                _entries[key] = entry;
            }

            if (entry.Occupancy >= limit)
                return null;

            entry.Occupancy++;
            return new BoundedKeyedLimiterLease(this, key);
        }
    }

    internal void Release(string key)
    {
        lock (_sync)
        {
            if (!_entries.TryGetValue(key, out Entry? entry))
                throw new InvalidOperationException($"bounded_keyed_limiter_release_unknown_key: key={key}");

            if (entry.Occupancy <= 0)
                throw new InvalidOperationException($"bounded_keyed_limiter_release_underflow: key={key}");

            entry.Occupancy--;
            if (entry.Occupancy == 0)
                _entries.Remove(key);
        }
    }

    bool EnsureWindowCapacity(HashSet<string> protectedKeys, long nowMs)
    {
        EvictExpiredWindows(nowMs);
        while (_entries.Count + _windows.Count >= _capacity)
        {
            if (!EvictOldestWindow(protectedKeys))
                return false;
        }

        return true;
    }

    void EvictExpiredWindows(long nowMs)
    {
        List<string>? expired = null;
        foreach (KeyValuePair<string, WindowEntry> pair in _windows)
        {
            if (nowMs - pair.Value.WindowStartMs < pair.Value.WindowDurationMs)
                continue;
            expired ??= [];
            expired.Add(pair.Key);
        }

        if (expired == null)
            return;
        foreach (string key in expired)
            _windows.Remove(key);
    }

    bool EvictOldestWindow(HashSet<string> protectedKeys)
    {
        string? oldestKey = null;
        long oldestStart = long.MaxValue;
        foreach (KeyValuePair<string, WindowEntry> pair in _windows)
        {
            if (protectedKeys.Contains(pair.Key))
                continue;
            if (pair.Value.WindowStartMs >= oldestStart)
                continue;
            oldestStart = pair.Value.WindowStartMs;
            oldestKey = pair.Key;
        }

        if (oldestKey == null)
            return false;

        _windows.Remove(oldestKey);
        return true;
    }

    sealed class Entry
    {
        public int Occupancy;
    }

    sealed class WindowEntry(long windowStartMs, int count, long windowDurationMs)
    {
        public long WindowStartMs = windowStartMs;
        public int Count = count;
        public long WindowDurationMs = windowDurationMs;
    }
}

/// <summary>Releases one <see cref="BoundedKeyedLimiter.TryAcquire"/> slot.</summary>
public sealed class BoundedKeyedLimiterLease : IDisposable
{
    readonly BoundedKeyedLimiter _owner;
    readonly string _key;
    int _released;

    internal BoundedKeyedLimiterLease(BoundedKeyedLimiter owner, string key)
    {
        _owner = owner;
        _key = key;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _released, 1) != 0)
            return;
        _owner.Release(_key);
    }
}

/// <summary>
/// Thread-safe string-keyed store with a fixed maximum entry count. Least-recently-used entries are evicted
/// when inserting a new key at capacity. Shares the bounded-key discipline with <see cref="BoundedKeyedLimiter"/>.
/// </summary>
public sealed class BoundedKeyedTable<TValue> where TValue : class
{
    readonly int _capacity;
    readonly object _sync = new();
    readonly Dictionary<string, LinkedListNode<TableEntry>> _index = new(StringComparer.Ordinal);
    readonly LinkedList<TableEntry> _lru = new();

    public BoundedKeyedTable(int capacity)
    {
        if (capacity < 1)
            throw new ArgumentOutOfRangeException(nameof(capacity));
        _capacity = capacity;
    }

    /// <summary>Current number of keys stored.</summary>
    public int KeyCount
    {
        get
        {
            lock (_sync)
                return _index.Count;
        }
    }

    /// <summary>Gets or creates the value for <paramref name="key"/>.</summary>
    public TValue GetOrAdd(string key, Func<TValue> factory)
    {
        if (string.IsNullOrEmpty(key))
            throw new ArgumentException("bounded_keyed_table_empty_key", nameof(key));
        ArgumentNullException.ThrowIfNull(factory);

        lock (_sync)
        {
            if (_index.TryGetValue(key, out LinkedListNode<TableEntry>? node))
            {
                Touch(node);
                return node.Value.Value;
            }

            if (_index.Count >= _capacity)
                EvictLeastRecentlyUsed();

            TValue created = factory();
            var entry = new TableEntry(key, created);
            var newNode = _lru.AddFirst(entry);
            _index[key] = newNode;
            return created;
        }
    }

    /// <summary>Removes a key if present.</summary>
    public void Remove(string key)
    {
        if (string.IsNullOrEmpty(key))
            return;

        lock (_sync)
        {
            if (!_index.TryGetValue(key, out LinkedListNode<TableEntry>? node))
                return;
            _lru.Remove(node);
            _index.Remove(key);
        }
    }

    void Touch(LinkedListNode<TableEntry> node)
    {
        _lru.Remove(node);
        _lru.AddFirst(node);
    }

    void EvictLeastRecentlyUsed()
    {
        LinkedListNode<TableEntry>? last = _lru.Last;
        if (last == null)
            throw new InvalidOperationException("bounded_keyed_table_evict_empty");

        _lru.RemoveLast();
        _index.Remove(last.Value.Key);
    }

    sealed class TableEntry(string key, TValue value)
    {
        public string Key { get; } = key;
        public TValue Value { get; } = value;
    }
}