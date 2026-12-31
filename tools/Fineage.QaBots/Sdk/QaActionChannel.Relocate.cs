using Fineage.Net.Contract;
using Fineage.QaBots.Behaviors;

namespace Fineage.QaBots.Sdk;

public sealed partial class QaActionChannel
{
    const int RelocateArrivalRadius = 250;

    public async Task<QaActionResult> LoadtestRelocateAsync(int x, int y, int z, TimeSpan budget, CancellationToken ct)
    {
        if (_bot.Stats.Disconnected)
            return new QaActionResult.Refused("disconnect", "zone session closed");

        DateTimeOffset deadline = DateTimeOffset.UtcNow + budget;
        int mark = _bot.ObservationLog.FrameCount;
        TrackPending("loadtest_relocate", budget, $"{x},{y},{z}");
        Trace.Record("out", nameof(NetOpcode.TeleportToLocation), $"dest={x},{y},{z}", DateTimeOffset.UtcNow);

        try
        {
            await _bot.TeleportToAsync(x, y, z, ct).ConfigureAwait(false);

            var waited = await WaitUntilAsync(
                TimeSpan.FromSeconds(Math.Min(12, (deadline - DateTimeOffset.UtcNow).TotalSeconds)),
                ct,
                () => TryLoadtestRelocateNear(mark, x, y),
                "no server relocate before Appearing");

            if (waited is QaActionResult.Refused)
                return waited;
            if (waited is not QaActionResult.Ok)
                return waited;

            try
            {
                await _bot.CompleteClientTeleportAppearingAsync(ct, "qa_loadtest_relocate").ConfigureAwait(false);
            }
            catch (InvalidOperationException ex)
            {
                return new QaActionResult.Refused("appearing_rejected", ex.Message);
            }

            return await WaitUntilAsync(
                deadline - DateTimeOffset.UtcNow,
                ct,
                () => TryLoadtestRelocateNear(mark, x, y),
                $"position not near {x},{y},{z} after loadtest relocate");
        }
        finally
        {
            DropPending("loadtest_relocate");
        }
    }

    QaActionResult? TryLoadtestRelocateNear(int afterFrame, int x, int y)
    {
        if (_bot.ObservationLog.ContainsRejectAfter(afterFrame, out string? code))
            return new QaActionResult.Refused(code ?? "reject", "loadtest teleport rejected");
        var pos = QaWorldProjector.Project(_bot);
        return Distance(pos.X, pos.Y, x, y) <= RelocateArrivalRadius
            ? new QaActionResult.Ok("relocated")
            : null;
    }
}