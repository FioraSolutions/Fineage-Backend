using Fineage.Net.Contract;

namespace Fineage.QaBots.Sdk;

public sealed partial class QaActionChannel
{
    public async Task<QaActionResult> EnableAutoSoulshotAsync(int shotItemId, bool enable, TimeSpan budget, CancellationToken ct)
    {
        var snapBefore = QaWorldProjector.Project(_bot);
        if (BagCount(shotItemId) <= 0)
            return new QaActionResult.Refused("missing_shot_item", $"item {shotItemId} not in bag");
        _ = snapBefore;

        int mark = _bot.ObservationLog.FrameCount;
        TrackPending("auto_soulshot", budget, $"item={shotItemId} enable={enable}");
        Trace.Record("out", nameof(NetOpcode.RequestAutoSoulShot), $"{shotItemId} enable={enable}", DateTimeOffset.UtcNow);
        await _bot.SendZoneAsync(
            NetOpcode.RequestAutoSoulShot,
            NetCodec.EncodeAutoSoulShot(new AutoSoulShotNetMsg { ItemId = shotItemId, Enabled = enable }),
            ct);

        return await WaitUntilAsync(
            budget,
            ct,
            () =>
            {
                if (_bot.ObservationLog.ContainsRejectAfter(mark, out string? code))
                    return new QaActionResult.Refused(code ?? "reject", "auto soulshot rejected");
                if (_bot.ObservationLog.ContainsOpcodeAfter(mark, NetOpcode.AutoSoulShot))
                    return new QaActionResult.Ok($"AutoSoulShot observed for {shotItemId} enable={enable}");
                return null;
            },
            "no AutoSoulShot confirmation");
    }

    /// <summary>Waits for a soulshot hit flag on outgoing attack damage after auto-shot was enabled.</summary>
    public async Task<QaActionResult> VerifyShotConsumptionAsync(
        int shotItemId,
        int targetObjectId,
        TimeSpan budget,
        CancellationToken ct)
    {
        int shotsBefore = BagCount(shotItemId);
        var attack = await AttackUntilKillAsync(
            targetObjectId,
            TimeSpan.FromSeconds(Math.Min(25, budget.TotalSeconds)),
            ct);
        if (attack is QaActionResult.Refused)
            return attack;

        return await WaitUntilAsync(
            budget,
            ct,
            () =>
            {
                int shotsAfter = BagCount(shotItemId);
                if (shotsAfter < shotsBefore)
                    return new QaActionResult.Ok($"shot stack {shotsBefore}->{shotsAfter} after attack");
                return null;
            },
            "shot item count did not decrease after attack");
    }
}