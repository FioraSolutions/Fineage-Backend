using Fineage.QaBots.Supervisor;

namespace Fineage.QaBots.Panel;

/// <summary>Hourly-budget rate limiter for the 24/7 panel orchestrator (no per-run 32 cap).</summary>
public sealed class QaPanelSupervisorRateLimiter : IQaSupervisorRateLimiter
{
    readonly QaPanelHourlyBudget _hourly;
    readonly Func<QaPanelSupervisorSettings> _settings;
    int _started;
    int _completed;
    int _suppressedExternalCalls;

    public QaPanelSupervisorRateLimiter(QaPanelHourlyBudget hourly, Func<QaPanelSupervisorSettings> settings)
    {
        _hourly = hourly;
        _settings = settings;
    }

    public bool TryAcquireExternalCall()
    {
        QaPanelSupervisorSettings s = _settings();
        if (!_hourly.TryAcquireCall(s.MaxCallsPerHour, s.MaxTokensPerHour, estimatedTokens: 0, out _))
        {
            NoteSuppressedExternalCall();
            return false;
        }

        Interlocked.Increment(ref _started);
        return true;
    }

    public void NoteExternalCallCompleted() => Interlocked.Increment(ref _completed);

    public void NoteSuppressedExternalCall() => Interlocked.Increment(ref _suppressedExternalCalls);

    public int SuppressedExternalCallCount => Volatile.Read(ref _suppressedExternalCalls);

    public int ExternalCallsStarted => Volatile.Read(ref _started);

    public int ExternalCallsCompleted => Volatile.Read(ref _completed);
}