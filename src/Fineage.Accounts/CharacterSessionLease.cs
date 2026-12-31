namespace Fineage.Accounts;

/// <summary>
/// How long a character's live-session lease (<see cref="IAccountStore.TryAcquireAccountSessionLease"/>) stays fresh without a
/// heartbeat from the zone that holds it.
/// <para>
/// The lease is what keeps a delete from removing a character under its own session, exactly as Mobius deletes only an
/// offline character from the character selection screen. A live zone refreshes the lease as the session persists, so a
/// crash cannot block a delete forever: after this long the lease is stale and the delete is allowed again.
/// </para>
/// </summary>
public static class CharacterSessionLease
{
    /// <summary>Lease length; a zone refreshes well within it (every presence save).</summary>
    public const long LengthMs = 60_000;

    /// <summary>How often the zone lease worker batches a heartbeat refresh for every online session (#1586).</summary>
    public static long RefreshPeriodMs => LengthMs / 4;

    /// <summary>
    /// When no refresh completes within this window while players are online, the worker logs an alarm before leases
    /// age out together (#1586).
    /// </summary>
    public static long WorkerStallAlarmAfterMs => LengthMs - RefreshPeriodMs;

    /// <summary>After a failed online refresh, retry before the next periodic tick (#1586 Batch 44).</summary>
    public const long RefreshRetryAfterMs = 2_500;

    /// <summary>Row-lock batch size for lease refresh and character heartbeat updates (#1586 Batch 48).</summary>
    public const int RefreshLockBatchSize = 100;
}
