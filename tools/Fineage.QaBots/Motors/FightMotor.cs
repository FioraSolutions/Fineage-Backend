namespace Fineage.QaBots.Motors;

public sealed class FightMotor
{
    public const int MeleePickRange = 450;
    static readonly TimeSpan HitWindow = TimeSpan.FromSeconds(5);
    static readonly TimeSpan BlacklistDuration = TimeSpan.FromSeconds(60);

    readonly IMotorProtocol _protocol;
    readonly MoveToMotor _move;
    readonly LootMotor _loot;
    readonly RestMotor _rest;
    readonly ReactiveDefenseMotor _defense;
    readonly Dictionary<int, DateTimeOffset> _blacklist = new();

    public FightMotor(IMotorProtocol protocol, MoveToMotor move)
    {
        _protocol = protocol;
        _move = move;
        _loot = new LootMotor(protocol);
        _rest = new RestMotor(protocol);
        _defense = new ReactiveDefenseMotor(protocol);
    }

    public async Task<MoveResult> HuntOnceAsync(int? fightTemplateId, CancellationToken ct)
    {
        ExpireBlacklist();
        await _rest.TickRestAsync(ct, allowSit: true);

        if (_protocol.IsDisconnected)
            return MoveResult.Refused("disconnect");

        var snap = _protocol.Observe();
        if (snap.MaxHp > 0 && snap.CurHp <= 0)
            return MoveResult.Dead();

        if (!_protocol.TryPickAttackTarget(fightTemplateId, MeleePickRange, out int target) || IsBlacklisted(target))
            return MoveResult.Arrived("no suitable target");

        await _rest.EnsureStandingAsync(ct);

        int killsBefore = _protocol.KillsBySelf;
        bool hit = await AttackWithRetryAsync(target, ct);
        if (!hit)
        {
            _blacklist[target] = _protocol.Time.GetUtcNow() + BlacklistDuration;
            return MoveResult.Blocked($"no hit on target {target} after retry");
        }

        DateTimeOffset killDeadline = _protocol.Time.GetUtcNow() + TimeSpan.FromSeconds(45);
        while (_protocol.Time.GetUtcNow() < killDeadline)
        {
            ct.ThrowIfCancellationRequested();
            if (_protocol.PollIncomingAttack(out int attacker))
            {
                await _defense.DefendAsync(attacker > 0 ? attacker : null, ct);
                continue;
            }

            if (_protocol.ObserveKillAfter(killsBefore))
            {
                await _loot.LootOwnDropsAsync(ct);
                await _rest.TickRestAsync(ct, allowSit: true);
                return MoveResult.Arrived("kill and loot cycle");
            }

            if (!_protocol.IsAttackTargetAlive(target))
                return MoveResult.Arrived("target gone");

            await _protocol.DelayAsync(TimeSpan.FromMilliseconds(200), ct);
        }

        return MoveResult.Blocked("kill not observed");
    }

    async Task<bool> AttackWithRetryAsync(int targetObjectId, CancellationToken ct)
    {
        if (await TryLandHitAsync(targetObjectId, ct))
            return true;
        if (await TryLandHitAsync(targetObjectId, ct))
            return true;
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
            {
                await _defense.DefendAsync(attacker > 0 ? attacker : null, ct);
                mark = _protocol.FrameCount;
                await _protocol.SendSelectAndAttackAsync(targetObjectId, ct);
            }

            if (_protocol.ObserveHitOnTargetAfter(mark, targetObjectId))
                return true;
            await _protocol.DelayAsync(TimeSpan.FromMilliseconds(100), ct);
        }

        return false;
    }

    void ExpireBlacklist()
    {
        DateTimeOffset now = _protocol.Time.GetUtcNow();
        foreach (var key in _blacklist.Keys.ToList())
        {
            if (_blacklist[key] <= now)
                _blacklist.Remove(key);
        }
    }

    bool IsBlacklisted(int targetObjectId) =>
        _blacklist.TryGetValue(targetObjectId, out var until) && until > _protocol.Time.GetUtcNow();
}