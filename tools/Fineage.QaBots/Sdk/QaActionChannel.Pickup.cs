using Fineage.Net.Contract;

namespace Fineage.QaBots.Sdk;

public sealed partial class QaActionChannel
{
    public Task<bool> SendPickupRequestAsync(int groundObjectId, CancellationToken ct) =>
        SendPickupRequestCoreAsync(groundObjectId, ct, trace: true);

    internal async Task<bool> SendPickupRequestCoreAsync(int groundObjectId, CancellationToken ct, bool trace)
    {
        int? gx = null, gy = null, gz = null;
        if (TryGetGroundItemPosition(groundObjectId, out int px, out int py, out int pz))
        {
            gx = px;
            gy = py;
            gz = pz;
        }

        if (IsLootPickupBlocked(groundObjectId))
            return false;

        if (!GroundLootIgnore.TryRegisterPickupSend(groundObjectId, Time, out _, gx, gy, gz))
            return false;

        if (_bot.IsSessionPickupBlocked(groundObjectId, Time.GetUtcNow()))
        {
            SyncSessionPickupBlock(groundObjectId);
            return false;
        }

        await PickupPacer.WaitForSlotAsync(ct).ConfigureAwait(false);
        if (trace)
            Trace.Record("out", nameof(NetOpcode.PickupRequest), $"ground={groundObjectId}", Time.GetUtcNow());
        await _bot.SendZoneAsync(
            NetOpcode.PickupRequest,
            NetCodec.EncodePickupRequest(new PickupRequestNetMsg { GroundObjectId = groundObjectId }),
            ct).ConfigureAwait(false);
        return true;
    }
}