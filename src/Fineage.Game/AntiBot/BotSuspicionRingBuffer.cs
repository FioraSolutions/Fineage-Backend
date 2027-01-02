namespace Fineage.Game.AntiBot;

/// <summary>Fixed-capacity overwrite ring for long samples (timestamps or quantized cells).</summary>
sealed class BotSuspicionRingBuffer
{
    readonly long[] _items;
    int _head;
    int _count;

    public BotSuspicionRingBuffer(int capacity)
    {
        if (capacity < 4)
            throw new ArgumentOutOfRangeException(nameof(capacity));
        _items = new long[capacity];
    }

    public int Count => _count;

    public void Add(long value)
    {
        _items[_head] = value;
        _head = (_head + 1) % _items.Length;
        if (_count < _items.Length)
            _count++;
    }

    public void CopyTo(Span<long> destination)
    {
        int n = Math.Min(_count, destination.Length);
        for (int i = 0; i < n; i++)
        {
            int index = (_head - _count + i + _items.Length) % _items.Length;
            destination[i] = _items[index];
        }
    }

    public void CopyTo(List<long> destination)
    {
        destination.Clear();
        for (int i = 0; i < _count; i++)
        {
            int index = (_head - _count + i + _items.Length) % _items.Length;
            destination.Add(_items[index]);
        }
    }
}