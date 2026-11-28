namespace Fineage.Zone.Combat;

/// <summary>What a <see cref="CombatTimer"/> does when it comes due.</summary>
public enum CombatTimerKind
{
    /// <summary>Mobius <c>HitTask</c> → <c>onHitTimer</c>: apply one melee hit.</summary>
    Hit,

    /// <summary>Mobius <c>NotifyAITask(EVT_READY_TO_ACT)</c> at <c>_attackEndTime</c>: the attacker may swing again.</summary>
    ReadyToAct
}

/// <summary>One scheduled combat event at an exact simulation millisecond.</summary>
public sealed record CombatTimer(CombatTimerKind Kind, long DueUnixMs, int AttackerId, long SwingSeq, PendingMeleeHit? Hit)
{
    public static CombatTimer ForHit(PendingMeleeHit hit) =>
        new(CombatTimerKind.Hit, hit.DueUnixMs, hit.AttackerId, 0, hit);

    public static CombatTimer ReadyToAct(int attackerId, long swingSeq, long dueUnixMs) =>
        new(CombatTimerKind.ReadyToAct, dueUnixMs, attackerId, swingSeq, null);
}

/// <summary>
/// Combat timers ordered by due time (ties in scheduling order). Drained by due time, each run at its own due
/// millisecond, not at the tick it happens to fall into: the live loop wakes for the earliest one between ticks and
/// every step drains what is due before its combat stages. World-owned: touch it only with world ownership.
/// </summary>
public sealed class CombatTimerQueue
{
    readonly PriorityQueue<CombatTimer, (long Due, long Order)> _queue = new();
    long _order;

    public int Count => _queue.Count;

    public void Schedule(CombatTimer timer) => _queue.Enqueue(timer, (timer.DueUnixMs, _order++));

    /// <summary>Due time of the earliest timer, or null when none is scheduled.</summary>
    public long? NextDueUnixMs => _queue.TryPeek(out _, out var key) ? key.Due : null;

    /// <summary>Takes the earliest timer when it is due at or before <paramref name="untilUnixMs"/>.</summary>
    public bool TryTakeDue(long untilUnixMs, out CombatTimer timer)
    {
        if (_queue.TryPeek(out var head, out var key) && key.Due <= untilUnixMs)
        {
            _queue.Dequeue();
            timer = head;
            return true;
        }
        timer = null!;
        return false;
    }

    /// <summary>Pending hits still scheduled (tests / diagnostics).</summary>
    public IEnumerable<PendingMeleeHit> PendingHits =>
        _queue.UnorderedItems.Select(i => i.Element.Hit).Where(h => h != null).Select(h => h!);
}
