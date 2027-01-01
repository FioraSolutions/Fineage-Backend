using Fineage.Net.Contract;

namespace Fineage.QaBots.Sdk;

public sealed partial class QaActionChannel
{
    public async Task SendPickupRequestAsync(int groundObjectId, CancellationToken ct)
    {
        int? gx = null, gy = null, gz = null;
        if (TryGetGroundItemPosition(groundObjectId, out int px, out int py, out int pz))
        {
            gx = px;
            gy = py;
            gz = pz;
        }

        if (GroundLootIgnore.IsPickupBlocked(groundObjectId, Time))
            return;

        await PickupPacer.WaitForSlotAsync(ct).ConfigureAwait(false);
        Trace.Record("out", nameof(NetOpcode.PickupRequest), $"ground={groundObjectId}", Time.GetUtcNow());
        await _bot.SendZoneAsync(
            NetOpcode.PickupRequest,
            NetCodec.EncodePickupRequest(new PickupRequestNetMsg { GroundObjectId = groundObjectId }),
            ct).ConfigureAwait(false);
        GroundLootIgnore.RecordPickupSent(groundObjectId, Time, gx, gy, gz);
    }
}