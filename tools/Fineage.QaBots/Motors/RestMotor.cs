namespace Fineage.QaBots.Motors;

public sealed class RestMotor
{
    public const double SitHpFraction = 0.40;
    public const double StandHpFraction = 0.85;

    readonly IMotorProtocol _protocol;

    public RestMotor(IMotorProtocol protocol) => _protocol = protocol;

    public static double HpFraction(Sdk.QaWorldSnapshot snap) =>
        snap.MaxHp > 0 ? snap.CurHp / (double)snap.MaxHp : 1.0;

    public async Task<bool> EnsureStandingAsync(CancellationToken ct) =>
        _protocol.IsSitting ? await _protocol.SendStandAsync(ct) : true;

    public async Task<bool> TickRestAsync(CancellationToken ct, bool allowSit)
    {
        var snap = _protocol.Observe();
        double hp = HpFraction(snap);
        if (hp >= StandHpFraction)
            return await EnsureStandingAsync(ct);

        if (!allowSit || hp >= SitHpFraction || _protocol.PollIncomingAttack(out _))
            return true;

        if (_protocol.IsSitting)
            return true;

        return await _protocol.SendSitAsync(ct);
    }
}