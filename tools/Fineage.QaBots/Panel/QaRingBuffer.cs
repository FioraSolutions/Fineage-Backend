namespace Fineage.QaBots.Panel;

public sealed class QaRingBuffer<T>
{
    readonly object _gate = new();
    readonly T[] _items;
    int _start;
    int _count;

    public QaRingBuffer(int capacity)
    {
        if (capacity < 1)
            throw new ArgumentOutOfRangeException(nameof(capacity));
        _items = new T[capacity];
    }

    public int Capacity => _items.Length;

    public int Count
    {
        get
        {
            lock (_gate)
                return _count;
        }
    }

    public void Add(T item)
    {
        lock (_gate)
        {
            if (_count < _items.Length)
            {
                _items[(_start + _count) % _items.Length] = item;
                _count++;
                return;
            }

            _items[_start] = item;
            _start = (_start + 1) % _items.Length;
        }
    }

    public IReadOnlyList<T> Snapshot()
    {
        lock (_gate)
        {
            if (_count == 0)
                return [];

            var copy = new T[_count];
            for (int i = 0; i < _count; i++)
                copy[i] = _items[(_start + i) % _items.Length]!;
            return copy;
        }
    }
}