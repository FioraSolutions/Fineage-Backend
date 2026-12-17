namespace Fineage.Net.Host;

/// <summary>
/// Thread-safe string-keyed store with a fixed maximum entry count. Least-recently-used entries are evicted
/// when inserting a new key at capacity. Shares the bounded-key discipline with <see cref="BoundedKeyedLimiter"/>.
/// </summary>
public sealed class BoundedKeyedLruCache<TValue> where TValue : class
{
    readonly int _capacity;
    readonly object _sync = new();
    readonly Dictionary<string, LinkedListNode<Entry>> _index = new(StringComparer.Ordinal);
    readonly LinkedList<Entry> _lru = new();

    public BoundedKeyedLruCache(int capacity)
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
            throw new ArgumentException("bounded_keyed_lru_empty_key", nameof(key));
        ArgumentNullException.ThrowIfNull(factory);

        lock (_sync)
        {
            if (_index.TryGetValue(key, out LinkedListNode<Entry>? node))
            {
                Touch(node);
                return node.Value.Value;
            }

            if (_index.Count >= _capacity)
                EvictLeastRecentlyUsed();

            TValue created = factory();
            var entry = new Entry(key, created);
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
            if (!_index.TryGetValue(key, out LinkedListNode<Entry>? node))
                return;
            _lru.Remove(node);
            _index.Remove(key);
        }
    }

    void Touch(LinkedListNode<Entry> node)
    {
        _lru.Remove(node);
        _lru.AddFirst(node);
    }

    void EvictLeastRecentlyUsed()
    {
        LinkedListNode<Entry>? last = _lru.Last;
        if (last == null)
            throw new InvalidOperationException("bounded_keyed_lru_evict_empty");

        _lru.RemoveLast();
        _index.Remove(last.Value.Key);
    }

    sealed class Entry(string key, TValue value)
    {
        public string Key { get; } = key;
        public TValue Value { get; } = value;
    }
}