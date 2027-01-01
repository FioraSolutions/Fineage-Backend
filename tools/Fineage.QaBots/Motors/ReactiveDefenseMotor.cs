namespace Fineage.QaBots.Motors;

public sealed class ReactiveDefenseMotor
{
    readonly IMotorProtocol _protocol;

    public ReactiveDefenseMotor(IMotorProtocol protocol) => _protocol = protocol;

    public async Task<bool> DefendAsync(int? attackerObjectId, CancellationToken ct)
    {
        await new RestMotor(_protocol).EnsureStandingAsync(ct);
        int target = attackerObjectId ?? 0;
        if (target <= 0 && !_protocol.TryPickAttackTarget(null, 900, out target))
            return false;

        int mark = _protocol.FrameCount;
        await _protocol.SendSelectAndAttackAsync(target, ct);
        DateTimeOffset deadline = _protocol.Time.GetUtcNow() + TimeSpan.FromSeconds(8);
        while (_protocol.Time.GetUtcNow() < deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (_protocol.ObserveHitOnTargetAfter(mark, target))
                return true;
            await _protocol.DelayAsync(TimeSpan.FromMilliseconds(100), ct);
        }

        return false;
    }
}