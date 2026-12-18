namespace Fineage.Security.Behavior;

sealed class BehavioralEventRingBuffer
{
    readonly BehavioralGameplayEvent[] _items;
    int _head;
    int _count;

    public BehavioralEventRingBuffer(int capacity)
    {
        if (capacity < 8)
            throw new ArgumentOutOfRangeException(nameof(capacity));
        _items = new BehavioralGameplayEvent[capacity];
    }

    public int Count => _count;

    public void Add(BehavioralGameplayEvent ev)
    {
        _items[_head] = ev;
        _head = (_head + 1) % _items.Length;
        if (_count < _items.Length)
            _count++;
    }

    public void CopyWindowTo(long minUnixMs, List<BehavioralGameplayEvent> destination)
    {
        destination.Clear();
        for (int i = 0; i < _count; i++)
        {
            int index = (_head - _count + i + _items.Length) % _items.Length;
            BehavioralGameplayEvent ev = _items[index];
            if (ev.UnixMilliseconds >= minUnixMs)
                destination.Add(ev);
        }
    }
}