namespace Fineage.QaBots.Motors;

public enum RestMotorOutcome
{
    Recovered,
    InterruptedByAttack,
    Dead,
    Timeout,
}

public sealed record RestThresholds(double SitHpFraction, double StandHpFraction);

public sealed class RestMotor
{
    public static readonly RestThresholds MotorDefaults = new(0.40, 0.85);

    readonly IMotorProtocol _protocol;

    public RestMotor(IMotorProtocol protocol) => _protocol = protocol;

    public static double HpFraction(Sdk.QaWorldSnapshot snap) =>
        snap.MaxHp > 0 ? snap.CurHp / (double)snap.MaxHp : 1.0;

    public async Task<bool> EnsureStandingAsync(CancellationToken ct) =>
        _protocol.IsSitting ? await _protocol.SendStandAsync(ct) : true;

    /// <summary>
    /// Sit when below <see cref="RestThresholds.SitHpFraction"/>; remain seated until
    /// <see cref="RestThresholds.StandHpFraction"/> unless attacked or dead.
    /// </summary>
    public async Task<RestMotorOutcome> RunRestSessionAsync(RestThresholds thresholds, CancellationToken ct)
    {
        DateTimeOffset deadline = _protocol.Time.GetUtcNow() + TimeSpan.FromMinutes(3);
        while (_protocol.Time.GetUtcNow() < deadline)
        {
            ct.ThrowIfCancellationRequested();
            _protocol.NoteObservationFrames();

            var snap = _protocol.Observe();
            if (snap.MaxHp > 0 && snap.CurHp <= 0)
                return RestMotorOutcome.Dead;

            if (_protocol.PollIncomingAttack(out _))
                return RestMotorOutcome.InterruptedByAttack;

            double hp = HpFraction(snap);
            if (hp >= thresholds.StandHpFraction)
            {
                await EnsureStandingAsync(ct);
                return RestMotorOutcome.Recovered;
            }

            if (hp < thresholds.SitHpFraction)
            {
                if (!_protocol.IsSitting && !await _protocol.SendSitAsync(ct))
                    return RestMotorOutcome.Timeout;
            }

            await _protocol.DelayAsync(TimeSpan.FromMilliseconds(250), ct);
        }

        return RestMotorOutcome.Timeout;
    }

}