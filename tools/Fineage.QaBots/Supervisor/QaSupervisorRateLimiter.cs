namespace Fineage.QaBots.Supervisor;

/// <summary>Bounds HTTP supervisor calls per QA run (offline path is never counted).</summary>
public class QaSupervisorRateLimiter : IQaSupervisorRateLimiter
{
    public const int MaxExternalCallsPerRun = 32;

    int _started;
    int _completed;
    int _suppressedExternalCalls;

    public bool TryAcquireExternalCall()
    {
        while (true)
        {
            int current = Volatile.Read(ref _started);
            if (current >= MaxExternalCallsPerRun)
                return false;
            if (Interlocked.CompareExchange(ref _started, current + 1, current) == current)
                return true;
        }
    }

    public void NoteExternalCallCompleted() => Interlocked.Increment(ref _completed);

    public void NoteSuppressedExternalCall() => Interlocked.Increment(ref _suppressedExternalCalls);

    public int SuppressedExternalCallCount => Volatile.Read(ref _suppressedExternalCalls);

    public int ExternalCallsStarted => Volatile.Read(ref _started);

    public int ExternalCallsCompleted => Volatile.Read(ref _completed);
}