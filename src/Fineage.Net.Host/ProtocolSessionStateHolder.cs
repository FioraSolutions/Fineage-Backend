namespace Fineage.Net.Host;

/// <summary>
/// Atomic protocol state transitions for one connection (#1314).
/// </summary>
public sealed class ProtocolSessionStateHolder
{
    int _state = (int)ProtocolSessionState.Connected;

    public ProtocolSessionState Current => (ProtocolSessionState)Volatile.Read(ref _state);

    public bool TryTransition(ProtocolSessionState expected, ProtocolSessionState next)
    {
        if (expected == next)
            return Current == expected;
        return Interlocked.CompareExchange(ref _state, (int)next, (int)expected) == (int)expected;
    }

    internal void SetState(ProtocolSessionState next) =>
        Volatile.Write(ref _state, (int)next);
}