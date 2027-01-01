namespace Fineage.QaBots.Supervisor;

public interface IQaSupervisorRateLimiter
{
    bool TryAcquireExternalCall();
    void NoteSuppressedExternalCall();
    void NoteExternalCallCompleted();
    int SuppressedExternalCallCount { get; }
    int ExternalCallsStarted { get; }
    int ExternalCallsCompleted { get; }
}