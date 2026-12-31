namespace Fineage.QaBots.Supervisor;

/// <summary>Bounds HTTP supervisor calls per QA run (offline path is never counted).</summary>
public sealed class QaSupervisorRateLimiter
{
    public const int MaxExternalCallsPerRun = 32;

    int _acquired;
    int _suppressedExternalCalls;

    public bool TryAcquireExternalCall()
    {
        while (true)
        {
            int current = Volatile.Read(ref _acquired);
            if (current >= MaxExternalCallsPerRun)
                return false;
            if (Interlocked.CompareExchange(ref _acquired, current + 1, current) == current)
                return true;
        }
    }

    public void NoteSuppressedExternalCall() => Interlocked.Increment(ref _suppressedExternalCalls);

    public int SuppressedExternalCallCount => Volatile.Read(ref _suppressedExternalCalls);

    public int ExternalCallsCompleted => Volatile.Read(ref _acquired);
}