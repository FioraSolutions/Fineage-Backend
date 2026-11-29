using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Simulation;

namespace Fineage.Zone.World;

/// <summary>
/// The one physical attack pipeline for players, NPCs and summons, after Mobius <c>Creature</c>:
/// <list type="bullet">
/// <item><see cref="CanStartSwing"/> = <c>!isAttackingNow()</c> (<see cref="AttackState.SwingEndUnixMs"/> =
/// <c>_attackEndTime</c>).</item>
/// <item><see cref="StartSwing"/> = <c>doAttack</c>: stamps the attack state, broadcasts the Attack packet, schedules each
/// hit (<c>HitTask</c> → <c>onHitTimer</c>) and ready-to-act (<c>EVT_READY_TO_ACT</c> at <c>_attackEndTime</c>) on the
/// combat timer queue at their exact due millisecond.</item>
/// <item><see cref="AbortAttack"/> = <c>abortAttack</c> + the intention drop of a move order, target change, stun or
/// death. A plain abort keeps the swing in flight (Mobius lets the started hit land); dropping it is explicit.</item>
/// <item><see cref="DrainCombatTimers"/>: timers run in due order, each with the clock pinned to its due time. The live
/// loop wakes for the earliest timer between ticks (<see cref="RunDueCombatTimers"/>); every step drains what is due
/// before its combat stages.</item>
/// </list>
/// </summary>
public sealed partial class ZoneWorld
{
    /// <summary>World stage that drains the combat timer queue (kept under its old name, it replaced the hit list).</summary>
    internal const string CombatTimersStage = "melee-hits";

    readonly CombatTimerQueue _combatTimers = new();

    /// <summary>Test hook: every melee hit that was applied, with the simulation ms it was applied at.</summary>
    internal Action<PendingMeleeHit, long>? MeleeHitAppliedForTest { get; set; }

    internal CombatTimerQueue CombatTimersForTest => _combatTimers;

    /// <summary>One hit of a swing: damage, flags and when it lands after the swing start.</summary>
    internal readonly record struct SwingHit(int Damage, byte Flags, long DueAfterMs, bool RechargeShots = false,
        bool AttackerLine = false);

    /// <summary>Mobius <c>!isAttackingNow()</c>: the previous swing of <paramref name="attacker"/> has ended.</summary>
    static bool CanStartSwing(ZoneEntity attacker, long now) => !attacker.Attack.IsAttackingNow(now);

    /// <summary>
    /// Mobius <c>Creature.doAttack</c> after the caller rolled the hits: the swing starts now and ends
    /// <paramref name="attackMs"/> later. Callers check <see cref="CanStartSwing"/> first; starting a swing over a running
    /// one is a bug, not something to paper over.
    /// </summary>
    void StartSwing(ZoneEntity attacker, ZoneEntity target, AttackMsg attack, long attackMs, long now, string kind,
        ReadOnlySpan<SwingHit> hits, params (string Key, object? Value)[] trace)
    {
        if (!CanStartSwing(attacker, now))
            throw new InvalidOperationException(
                $"StartSwing: {kind} {attacker.ObjectId} is still swinging until {attacker.Attack.SwingEndUnixMs} (now {now})");
        if (hits.Length == 0)
            throw new ArgumentException("A swing has at least one hit.", nameof(hits));

        long prevEnd = attacker.Attack.SwingEndUnixMs;
        attacker.Attack.Begin(target.ObjectId, now, attackMs);
        long seq = attacker.Attack.SwingSeq;
        FanoutAttack(attacker, target, attack);
        if (CombatTrace.Enabled)
        {
            var fields = new List<(string Key, object? Value)>(16)
            {
                ("t", now), ("atk", attacker.ObjectId), ("tgt", target.ObjectId), ("kind", kind)
            };
            fields.AddRange(trace);
            fields.Add(("atkMs", attackMs));
            fields.Add(("hitDue", now + hits[0].DueAfterMs));
            fields.Add(("dmg", hits[0].Damage));
            fields.Add(("flags", hits[0].Flags));
            fields.Add(("swingEnd", now + attackMs));
            fields.Add(("prevSwingEnd", prevEnd));
            fields.Add(("sincePrevEndMs", prevEnd > 0 ? now - prevEnd : -1));
            CombatTrace.Write("combat.swing", fields.ToArray());
        }

        foreach (var hit in hits)
        {
            ScheduleCombatTimer(CombatTimer.ForHit(new PendingMeleeHit(attacker.ObjectId, target.ObjectId, hit.Damage,
                now + hit.DueAfterMs, hit.Flags, hit.RechargeShots, hit.AttackerLine, SwingUnixMs: now, SwingSeq: seq)));
        }
        ScheduleCombatTimer(CombatTimer.ReadyToAct(attacker.ObjectId, seq, now + attackMs));
    }

    /// <summary>
    /// A hit outside a swing's own rows (pole splash, a skill's physical blow) on the same timer queue. It belongs to the
    /// attacker's current swing, so an abort that drops the swing in flight drops it too.
    /// </summary>
    void QueueMeleeHit(PendingMeleeHit hit)
    {
        if (hit.SwingSeq == 0 && _byId.TryGetValue(hit.AttackerId, out var attacker))
            hit = hit with { SwingSeq = attacker.Attack.SwingSeq };
        ScheduleCombatTimer(CombatTimer.ForHit(hit));
    }

    /// <summary>The queue is world bookkeeping: inside a region body the add waits for the stage barrier.</summary>
    void ScheduleCombatTimer(CombatTimer timer) => AtBarrier(() => _combatTimers.Schedule(timer));

    /// <summary>
    /// Mobius <c>abortAttack</c> together with the intention change that caused it (move order, target change,
    /// stun, death, curse): the player's ATTACK intention and approach are dropped. With
    /// <paramref name="dropSwingInFlight"/> the started swing is cancelled too (its hits never land, the attacker may
    /// act at once); otherwise it lands as in Mobius.
    /// </summary>
    void AbortAttack(ZoneEntity entity, string reason, bool dropSwingInFlight = false)
    {
        long now = NowUnixMs();
        int target = entity.Kind == ZoneEntityKind.Player ? entity.Intent.AutoAttackTargetId : entity.AggroTargetId;
        bool swinging = entity.Attack.IsAttackingNow(now);
        if (entity.Kind == ZoneEntityKind.Player)
        {
            entity.Intent.AutoAttackTargetId = 0;
            entity.Intent.ClearApproach();
        }
        if (dropSwingInFlight)
            entity.Attack.CancelInFlight(now);
        if (CombatTrace.Enabled && (target > 0 || swinging))
            CombatTrace.Write("combat.abort",
                ("t", now), ("atk", entity.ObjectId), ("tgt", target), ("reason", reason), ("swinging", swinging),
                ("swingEnd", entity.Attack.SwingEndUnixMs), ("dropSwing", dropSwingInFlight));
    }

    /// <summary>World stage <see cref="CombatTimersStage"/>: every timer due by the stage's time, in due order.</summary>
    void DrainCombatTimers(TickContext tick)
    {
        while (_combatTimers.TryTakeDue(tick.NowUnixMs, out var timer))
        {
            using (_simulationClock.Pin(tick with { NowUnixMs = timer.DueUnixMs }))
                FireCombatTimer(timer);
        }
    }

    void FireCombatTimer(CombatTimer timer)
    {
        long now = timer.DueUnixMs;
        switch (timer.Kind)
        {
            case CombatTimerKind.Hit:
                var hit = timer.Hit ?? throw new InvalidOperationException("Hit timer without a hit.");
                if (_byId.TryGetValue(hit.AttackerId, out var attacker) && attacker.Attack.IsCancelled(hit.SwingSeq))
                {
                    TraceHitDropped(hit, now, "swing-aborted");
                    return;
                }
                ResolveMeleeHit(hit, now);
                return;
            case CombatTimerKind.ReadyToAct:
                OnReadyToAct(timer.AttackerId, timer.SwingSeq, now);
                return;
            default:
                throw new InvalidOperationException($"Unknown combat timer kind {timer.Kind}.");
        }
    }

    /// <summary>
    /// Mobius <c>EVT_READY_TO_ACT</c> at <c>_attackEndTime</c>: the attacker thinks again at once (player auto-attack,
    /// monster thinkAttack, summon think), so the next swing of a running fight starts exactly one attack time after the
    /// previous one, not on the next tick. Movers are advanced to the timer's millisecond first.
    /// </summary>
    void OnReadyToAct(int attackerId, long swingSeq, long now)
    {
        if (!_byId.TryGetValue(attackerId, out var attacker) || attacker.Attack.SwingSeq != swingSeq || attacker.Dead)
            return;
        if (attacker.Kind == ZoneEntityKind.Player)
        {
            // Mobius PlayerAI.notifyActionReadyToAct: a saved MOVE_TO is replayed first (setIntentionMoveTo drops
            // the ATTACK intention), so the next swing is not started.
            if (attacker.Session != null && attacker.Intent.QueuedMove is { } queued && !IsCasting(attacker, now))
            {
                attacker.Intent.QueuedMove = null;
                TryMove(attacker.Session, queued.DestX, queued.DestY, queued.DestZ);
                return;
            }
            if (attacker.Session != null && attacker.Intent.AutoAttackTargetId > 0)
                TickAutoAttack(attacker, now, settledByStage: false);
            return;
        }
        if (attacker.Summon is { } summon)
        {
            if (summon.TargetId != 0 && _byId.TryGetValue(summon.OwnerObjectId, out var owner) && owner.Session != null)
            {
                AdvanceMove(attacker, now);
                if (_byId.TryGetValue(summon.TargetId, out var summonTarget))
                    AdvanceMove(summonTarget, now);
                ThinkSummon(owner, attacker, summon, now);
            }
            return;
        }
        if (attacker.Kind == ZoneEntityKind.Npc && attacker.AggroTargetId > 0)
        {
            AdvanceMove(attacker, now);
            if (_byId.TryGetValue(attacker.AggroTargetId, out var victim))
                AdvanceMove(victim, now);
            MobAttackEntity(attackerId, now);
        }
    }

    /// <summary>Ms until the earliest combat timer, from the live loop's simulation instant; long.MaxValue when none.</summary>
    long MillisecondsUntilNextCombatTimer(long wallUnixMs) =>
        _combatTimers.NextDueUnixMs is long due ? due - _simulationClock.SimulationNowUnixMs(wallUnixMs) : long.MaxValue;

    /// <summary>
    /// Live loop, between ticks: runs the combat timers due by now as a short step pinned to their due times, so a hit
    /// or the next swing goes out at its millisecond instead of waiting for the tick boundary.
    /// </summary>
    void RunDueCombatTimers()
    {
        long wall = _simulationClock.WallUnixMs();
        long simulationNow = _simulationClock.SimulationNowUnixMs(wall);
        RunStep(_ =>
        {
            _fanout.ConfigureSequence(_simulationTicks.Tick + 1, phase: 2);
            _simulationTicks.RunAt(CombatTimersStage, simulationNow, wall);
        });
    }

    /// <summary>Test hook: drain the timers due by <paramref name="untilUnixMs"/> (each at its due ms) without a tick.</summary>
    internal void RunCombatTimersUntilForTest(long untilUnixMs)
    {
        RunStep(wall => _simulationTicks.RunAt(CombatTimersStage, untilUnixMs, wall));
        _fanoutDispatcher.WaitUntilIdle();
    }
}

/// <summary>What <c>ZoneWorld.TryAttack</c> did with an attack request.</summary>
enum AttackOutcomeKind
{
    /// <summary>The swing started; <see cref="AttackOutcome.ReadyUnixMs"/> is its end.</summary>
    Swung,

    /// <summary>Out of reach: running to the target, first swing on arrival at <see cref="AttackOutcome.ReadyUnixMs"/>.</summary>
    Approaching,

    /// <summary>In reach but a swing or cast is still running until <see cref="AttackOutcome.ReadyUnixMs"/>.</summary>
    Waiting,

    /// <summary>No attack: <see cref="AttackOutcome.Error"/> rejects the request, null is a plain ActionFailed.</summary>
    Refused
}

readonly record struct AttackOutcome(AttackOutcomeKind Kind, long ReadyUnixMs, string? Error)
{
    public static AttackOutcome Swung(long swingEndUnixMs) => new(AttackOutcomeKind.Swung, swingEndUnixMs, null);
    public static AttackOutcome Approaching(long arriveUnixMs) => new(AttackOutcomeKind.Approaching, arriveUnixMs, null);
    public static AttackOutcome Waiting(long untilUnixMs) => new(AttackOutcomeKind.Waiting, untilUnixMs, null);
    public static AttackOutcome Refused(string? error = null) => new(AttackOutcomeKind.Refused, 0, error);
}
