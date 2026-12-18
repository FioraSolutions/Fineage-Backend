namespace Fineage.Accounts;

/// <summary>
/// Fencing token for durable character writes: must match the active account session lease
/// (<see cref="IAccountStore.TryAcquireAccountSessionLease"/>).
/// </summary>
public readonly record struct AccountSessionFence(Guid SessionId, long Generation)
{
    public bool IsValid => Generation > 0 && SessionId != Guid.Empty;

    public void RequireValid(string context)
    {
        if (!IsValid)
            throw new InvalidOperationException($"account session fence is required for {context}");
    }
}

public enum AccountSessionLeaseCaptureMode
{
    /// <summary>Login→Zone handoff: takeover on the same zone; refuse a fresh lease on another zone.</summary>
    HandoffTicket,

    /// <summary>Refuse when any other session still holds a fresh lease (parallel capture tests).</summary>
    Exclusive,
}

public enum AccountSessionLeaseAcquireStatus
{
    Acquired,
    HeldByOtherSession,
    HeldByOtherZone,
}

public static class AccountSessionLeaseClock
{
    public static TimeProvider TimeProvider { get; set; } = TimeProvider.System;

    public static long NowUnixMs() =>
        TimeProvider.GetUtcNow().ToUnixTimeMilliseconds();

    public static bool IsHeartbeatFresh(long heartbeatMs) =>
        NowUnixMs() - heartbeatMs < CharacterSessionLease.LengthMs;
}