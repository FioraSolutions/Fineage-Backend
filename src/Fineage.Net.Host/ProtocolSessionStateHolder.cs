namespace Fineage.Net.Host;

/// <summary>
/// Atomic protocol state transitions for one connection (#1314).
/// Session state and hello completion share one word so gate checks are consistent.
/// </summary>
public sealed class ProtocolSessionStateHolder
{
    const int HelloCompletedBit = 1 << 16;

    int _packed = (int)ProtocolSessionState.Connected;

    public ProtocolSessionState Current =>
        (ProtocolSessionState)(Volatile.Read(ref _packed) & (HelloCompletedBit - 1));

    public bool HelloCompleted =>
        (Volatile.Read(ref _packed) & HelloCompletedBit) != 0;

    public ProtocolSessionSnapshot Snapshot()
    {
        int packed = Volatile.Read(ref _packed);
        return new ProtocolSessionSnapshot(
            (ProtocolSessionState)(packed & (HelloCompletedBit - 1)),
            (packed & HelloCompletedBit) != 0);
    }

    public void MarkHelloCompleted()
    {
        while (true)
        {
            int packed = Volatile.Read(ref _packed);
            if ((packed & HelloCompletedBit) != 0)
                return;
            if (Interlocked.CompareExchange(ref _packed, packed | HelloCompletedBit, packed) == packed)
                return;
        }
    }

    public bool TryTransition(ProtocolSessionState expected, ProtocolSessionState next)
    {
        if (expected == next)
            return Current == expected;

        while (true)
        {
            int packed = Volatile.Read(ref _packed);
            var state = (ProtocolSessionState)(packed & (HelloCompletedBit - 1));
            if (state != expected)
                return false;

            int desired = (packed & HelloCompletedBit) | (int)next;
            if (Interlocked.CompareExchange(ref _packed, desired, packed) == packed)
                return true;
        }
    }
}

public readonly record struct ProtocolSessionSnapshot(ProtocolSessionState State, bool HelloCompleted);