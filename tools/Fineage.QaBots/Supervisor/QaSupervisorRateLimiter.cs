namespace Fineage.QaBots.Supervisor;

/// <summary>Reserved for future external/HTTP supervisor calls. Internal offline eval is never suppressed.</summary>
public sealed class QaSupervisorRateLimiter
{
    int _suppressedExternalCalls;

    public bool TryAcquireExternalCall() => true;

    public void NoteSuppressedExternalCall() => Interlocked.Increment(ref _suppressedExternalCalls);

    public int SuppressedExternalCallCount => Volatile.Read(ref _suppressedExternalCalls);
}