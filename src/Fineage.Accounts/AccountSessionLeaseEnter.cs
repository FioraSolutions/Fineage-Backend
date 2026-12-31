namespace Fineage.Accounts;

/// <summary>One online character's lease the zone worker refreshes in a batch (#1586).</summary>
public readonly record struct AccountSessionLeaseOnlineSession(
    string Account,
    int CharacterId,
    AccountSessionFence Fence);

public enum AccountSessionLeaseEnterStatus
{
    /// <summary>In-process mirror already shows another session or generation owns the account.</summary>
    MirrorRefused,

    /// <summary>The durable lease row does not match the ticket fence (another zone, handoff, or expiry).</summary>
    DatabaseRefused,

    Confirmed,
}

public readonly record struct AccountSessionLeaseEnterResult(AccountSessionLeaseEnterStatus Status);