using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Motors;

public sealed class FightMotor
{
    public const int MeleePickRange = 450;
    static readonly TimeSpan HitWindow = TimeSpan.FromSeconds(6);
    public const int MaxAttackAttemptsPerTarget = 2;
    static readonly TimeSpan PostDeathKillGrace = TimeSpan.FromSeconds(2);

    readonly IMotorProtocol _protocol;
    readonly MoveToMotor _move;
    readonly LootMotor _loot;
    readonly RestMotor _rest;
    readonly ReactiveDefenseMotor _defense;

    public FightMotor(IMotorProtocol protocol, MoveToMotor move)
    {
        _protocol = protocol;
        _move = move;
        _loot = new LootMotor(protocol, move);
        _rest = new RestMotor(protocol);
        _defense = new ReactiveDefenseMotor(protocol);
    }

    public async Task<MoveResult> HuntOnceAsync(
        int? fightTemplateId,
        CancellationToken ct,
        (int X, int Y, int Z)? approachAnchor = null)
    {
        QaHuntSliceContext fallback = new(
            new Oracle.HuntingGround("ad_hoc", "ad hoc", 1, 80, "", 0, 0, 0, fightTemplateId is int tid ? [tid] : [], []),
            _protocol.Observe().Level,
            fightTemplateId,
            approachAnchor ?? (0, 0, 0));
        return await HuntOnceAsync(fallback, ct).ConfigureAwait(false);
    }

    public async Task<MoveResult> HuntOnceAsync(QaHuntSliceContext hunt, CancellationToken ct)
    {
        if (_protocol.IsDisconnected)
            return MoveResult.Refused("disconnect");

        var snap = _protocol.Observe();
        if (snap.MaxHp > 0 && snap.CurHp <= 0)
            return MoveResult.Dead();

        for (int engage = 0; engage < 4; engage++)
        {
            if (!TryPickHuntTarget(hunt, out int target))
                break;

            await _rest.EnsureStandingAsync(ct);

            int killsBefore = _protocol.KillsBySelf;
            bool hit = await AttackWithRetryAsync(target, ct);
            if (hit)
            {
                DateTimeOffset killDeadline = _protocol.Time.GetUtcNow() + TimeSpan.FromSeconds(45);
                while (_protocol.Time.GetUtcNow() < killDeadline)
                {
                    ct.ThrowIfCancellationRequested();
                    if (await TryCompleteKillCycleAsync(killsBefore, target, ct))
                        return MoveResult.Arrived("kill and loot cycle");

                    if (_protocol.PollIncomingAttack(out int attacker))
                        await HandleIncomingAttackAsync(target, attacker, ct);

                    await _protocol.DelayAsync(TimeSpan.FromMilliseconds(200), ct);
                }

                if (await TryCompleteKillCycleAsync(killsBefore, target, ct))
                    return MoveResult.Arrived("kill and loot cycle");

                return MoveResult.Blocked("kill not observed");
            }

            if (_protocol.IsHuntTargetIgnored(target))
                continue;
        }

        if (TryPickHuntTarget(hunt, out _))
            return MoveResult.Blocked("visible targets remain but melee failed");

        if (_protocol.HasIgnoredHuntTargetsVisible(hunt))
            return MoveResult.Blocked("unreachable hunt targets ignored");

        if (hunt.ApproachAnchor is { X: var ax, Y: var ay, Z: var az } && (ax != 0 || ay != 0 || az != 0))
        {
            if (_protocol.HasPendingCombatApproach())
                return MoveResult.Blocked("combat approach in progress");

            var approach = await _move.RunAsync(
                ax,
                ay,
                az,
                ct,
                onInterrupted: async inner =>
                {
                    if (TryPickHuntTarget(hunt, out _))
                        return MoveResult.Arrived("hunt target visible");
                    return null;
                }).ConfigureAwait(false);
            if (TryPickHuntTarget(hunt, out _))
                return MoveResult.Arrived("hunt anchor approach revealed target");

            if (approach.Kind is MoveResultKind.Arrived)
                return MoveResult.Arrived("approaching hunt anchor");
            return approach;
        }

        return MoveResult.Blocked("no suitable target - relocate or exit peace");
    }

    bool TryPickHuntTarget(QaHuntSliceContext hunt, out int targetObjectId)
    {
        if (_protocol.TryPickHuntTarget(hunt.Ground, hunt.PlayerLevel, MeleePickRange, out targetObjectId)
            && !_protocol.IsHuntTargetIgnored(targetObjectId))
            return true;

        if (hunt.PreferredMobTemplateId is int tid
            && _protocol.TryPickAttackTarget(tid, MeleePickRange, out targetObjectId)
            && !_protocol.IsHuntTargetIgnored(targetObjectId))
            return true;

        targetObjectId = 0;
        return false;
    }

    async Task<bool> TryCompleteKillCycleAsync(int killsBefore, int target, CancellationToken ct)
    {
        if (_protocol.ObserveKillAfter(killsBefore))
        {
            await _loot.LootOwnDropsAsync(ct);
            if (HpNeedsPostKillRest())
            {
                await _rest.RunRestSessionAsync(RestMotor.MotorDefaults, ct);
            }

            return true;
        }

        if (!_protocol.IsAttackTargetAlive(target))
        {
            DateTimeOffset grace = _protocol.Time.GetUtcNow() + PostDeathKillGrace;
            while (_protocol.Time.GetUtcNow() < grace)
            {
                ct.ThrowIfCancellationRequested();
                if (_protocol.ObserveKillAfter(killsBefore))
                {
                    await _loot.LootOwnDropsAsync(ct);
                    return true;
                }

                await _protocol.DelayAsync(TimeSpan.FromMilliseconds(100), ct);
            }
        }

        return false;
    }

    bool HpNeedsPostKillRest()
    {
        double hp = RestMotor.HpFraction(_protocol.Observe());
        return hp < RestMotor.MotorDefaults.StandHpFraction;
    }

    async Task HandleIncomingAttackAsync(int stickyTarget, int attackerObjectId, CancellationToken ct)
    {
        if (attackerObjectId > 0 && attackerObjectId != stickyTarget)
            await _defense.DefendAsync(attackerObjectId, ct);
    }

    async Task<bool> AttackWithRetryAsync(int targetObjectId, CancellationToken ct)
    {
        for (int attempt = 0; attempt < MaxAttackAttemptsPerTarget; attempt++)
        {
            if (await TryLandHitAsync(targetObjectId, ct))
            {
                _protocol.RecordHuntHit(targetObjectId);
                return true;
            }

            _protocol.RecordFailedHuntEngagement(targetObjectId);
            if (_protocol.IsHuntTargetIgnored(targetObjectId))
                return false;
        }

        return false;
    }

    async Task<bool> TryLandHitAsync(int targetObjectId, CancellationToken ct)
    {
        int mark = _protocol.FrameCount;
        await _protocol.SendSelectAndAttackAsync(targetObjectId, ct);
        DateTimeOffset deadline = _protocol.Time.GetUtcNow() + HitWindow;
        while (_protocol.Time.GetUtcNow() < deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (_protocol.PollIncomingAttack(out int attacker))
                await HandleIncomingAttackAsync(targetObjectId, attacker, ct);

            if (_protocol.ObserveHitOnTargetAfter(mark, targetObjectId))
                return true;
            await _protocol.DelayAsync(TimeSpan.FromMilliseconds(100), ct);
        }

        return false;
    }
}