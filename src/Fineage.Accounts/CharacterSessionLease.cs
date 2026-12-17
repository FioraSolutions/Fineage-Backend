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
}
