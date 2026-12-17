using System.Collections.Generic;

namespace Fineage.Net.Host;

/// <summary>
/// Thread-safe occupancy counter per string key. A key exists only while its occupancy is non-zero;
/// capacity bounds the number of concurrently occupied keys.
/// </summary>
public sealed class BoundedKeyedLimiter
{
    readonly int _capacity;
    readonly object _sync = new();
    readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);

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
                return _entries.Count;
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
                if (_entries.Count >= _capacity)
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

    sealed class Entry
    {
        public int Occupancy;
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