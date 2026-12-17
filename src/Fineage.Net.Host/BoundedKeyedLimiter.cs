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

        for (int i = 0; i < limits.Length; i++)
        {
            if (string.IsNullOrEmpty(limits[i].Key))
                throw new ArgumentException("bounded_keyed_limiter_empty_key", nameof(limits));
            if (limits[i].Limit < 1)
                throw new ArgumentOutOfRangeException(nameof(limits));
        }

        long nowMs = time.GetUtcNow().ToUnixTimeMilliseconds();
        long windowMs = (long)window.TotalMilliseconds;

        lock (_sync)
        {
            EvictExpiredWindows(nowMs, windowMs);
            int newKeysNeeded = 0;
            var plans = new WindowPlan[limits.Length];
            for (int i = 0; i < limits.Length; i++)
            {
                WindowLimit rule = limits[i];
                if (!_windows.TryGetValue(rule.Key, out WindowEntry? entry))
                {
                    newKeysNeeded++;
                    plans[i] = new WindowPlan(rule.Key, nowMs, 1, IsNewKey: true);
                    continue;
                }

                long start = entry.WindowStartMs;
                int count = entry.Count;
                if (nowMs - start >= windowMs)
                {
                    start = nowMs;
                    count = 1;
                }
                else if (count >= rule.Limit)
                {
                    return false;
                }
                else
                {
                    count++;
                }

                plans[i] = new WindowPlan(rule.Key, start, count, IsNewKey: false);
            }

            if (_entries.Count + _windows.Count + newKeysNeeded > _capacity)
            {
                if (!EnsureWindowCapacity(nowMs, windowMs))
                    return false;
                if (_entries.Count + _windows.Count + newKeysNeeded > _capacity)
                    return false;
            }

            for (int i = 0; i < plans.Length; i++)
            {
                WindowPlan plan = plans[i];
                if (plan.IsNewKey)
                {
                    _windows[plan.Key] = new WindowEntry(plan.WindowStartMs, plan.Count);
                    continue;
                }

                WindowEntry live = _windows[plan.Key];
                live.WindowStartMs = plan.WindowStartMs;
                live.Count = plan.Count;
            }

            return true;
        }
    }

    readonly record struct WindowPlan(string Key, long WindowStartMs, int Count, bool IsNewKey);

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
            EvictExpiredWindows(nowMs, windowMs);
            if (!_windows.TryGetValue(key, out WindowEntry? entry))
            {
                if (!EnsureWindowCapacity(nowMs, windowMs))
                    return false;
                _windows[key] = new WindowEntry(nowMs, 1);
                return true;
            }

            if (nowMs - entry.WindowStartMs >= windowMs)
            {
                entry.WindowStartMs = nowMs;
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

    bool EnsureWindowCapacity(long nowMs, long windowMs)
    {
        if (_entries.Count + _windows.Count < _capacity)
            return true;
        EvictExpiredWindows(nowMs, windowMs);
        if (_entries.Count + _windows.Count < _capacity)
            return true;
        EvictOldestWindow();
        return _entries.Count + _windows.Count < _capacity;
    }

    void EvictExpiredWindows(long nowMs, long windowMs)
    {
        List<string>? expired = null;
        foreach (KeyValuePair<string, WindowEntry> pair in _windows)
        {
            if (nowMs - pair.Value.WindowStartMs < windowMs)
                continue;
            expired ??= [];
            expired.Add(pair.Key);
        }

        if (expired == null)
            return;
        foreach (string key in expired)
            _windows.Remove(key);
    }

    void EvictOldestWindow()
    {
        string? oldestKey = null;
        long oldestStart = long.MaxValue;
        foreach (KeyValuePair<string, WindowEntry> pair in _windows)
        {
            if (pair.Value.WindowStartMs >= oldestStart)
                continue;
            oldestStart = pair.Value.WindowStartMs;
            oldestKey = pair.Key;
        }

        if (oldestKey != null)
            _windows.Remove(oldestKey);
    }

    sealed class Entry
    {
        public int Occupancy;
    }

    sealed class WindowEntry(long windowStartMs, int count)
    {
        public long WindowStartMs = windowStartMs;
        public int Count = count;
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