namespace Fineage.Zone.Combat;

/// <summary>
/// Mobius <c>Creature</c> attack fields for one creature, player or NPC: the swing in flight
/// (<c>_attackEndTime</c>, <c>isAttackingNow</c>) and its target. Written only by the attack pipeline
/// (<c>ZoneWorld.StartSwing</c>); a cancel (move order, target change, stun) never rewinds it, so cancel and re-attack
/// cannot start a swing before the previous one has ended.
/// </summary>
public sealed class AttackState
{
    /// <summary>When the current (or last) swing started: its Attack packet went out.</summary>
    public long SwingStartUnixMs { get; private set; }

    /// <summary>Mobius <c>_attackEndTime</c>: swing start + the attack time (bow: + reuse).</summary>
    public long SwingEndUnixMs { get; private set; }

    /// <summary>Target of the current (or last) swing.</summary>
    public int TargetId { get; private set; }

    /// <summary>Increments on every swing; a ready-to-act timer of an older swing is stale.</summary>
    public long SwingSeq { get; private set; }

    /// <summary>Hits of swings up to this sequence were cancelled (<see cref="CancelInFlight"/>) and must not land.</summary>
    public long CancelledThroughSeq { get; private set; }

    /// <summary>Mobius <c>isAttackingNow</c>: <c>_attackEndTime &gt; now</c>.</summary>
    public bool IsAttackingNow(long now) => now < SwingEndUnixMs;

    internal void Begin(int targetId, long now, long attackMs)
    {
        if (attackMs <= 0)
            throw new ArgumentOutOfRangeException(nameof(attackMs), attackMs, "A swing needs a positive attack time.");
        SwingSeq++;
        TargetId = targetId;
        SwingStartUnixMs = now;
        SwingEndUnixMs = now + attackMs;
    }

    /// <summary>
    /// The swing in flight is dropped (paralysis-style aborts, raid curse, hate deleted): its pending hits will not
    /// land and the attacker is free to act again at <paramref name="now"/>.
    /// </summary>
    internal void CancelInFlight(long now)
    {
        CancelledThroughSeq = SwingSeq;
        if (SwingEndUnixMs > now)
            SwingEndUnixMs = now;
    }

    /// <summary>True when a hit scheduled under <paramref name="swingSeq"/> was cancelled.</summary>
    public bool IsCancelled(long swingSeq) => swingSeq <= CancelledThroughSeq && CancelledThroughSeq > 0;

    /// <summary>Test hook: forget the swing in flight so the next attack starts at once.</summary>
    internal void ResetAttackCycle()
    {
        SwingStartUnixMs = 0;
        SwingEndUnixMs = 0;
        TargetId = 0;
    }
}
