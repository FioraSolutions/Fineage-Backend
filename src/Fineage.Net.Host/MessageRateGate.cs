namespace Fineage.Net.Host;

/// <summary>Fixed one-second window. One instance per connection, used on the read loop only.</summary>
public sealed class MessageRateGate
{
    readonly int _maxPerSecond;
    readonly Func<int> _tickMs;
    int _windowStart;
    int _count;

    public MessageRateGate(int maxPerSecond, Func<int>? tickMs = null)
    {
        _maxPerSecond = Math.Max(1, maxPerSecond);
        _tickMs = tickMs ?? (static () => Environment.TickCount);
        _windowStart = _tickMs();
    }

    public bool TryConsume()
    {
        int now = _tickMs();
        if (unchecked(now - _windowStart) >= 1000)
        {
            _windowStart = now;
            _count = 0;
        }

        if (_count >= _maxPerSecond)
            return false;

        _count++;
        return true;
    }
}
