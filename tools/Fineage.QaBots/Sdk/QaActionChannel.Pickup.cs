using Fineage.Net.Contract;

namespace Fineage.QaBots.Sdk;

public sealed partial class QaActionChannel
{
    public async Task SendPickupRequestAsync(int groundObjectId, CancellationToken ct)
    {
        await PickupPacer.WaitForSlotAsync(ct).ConfigureAwait(false);
        Trace.Record("out", nameof(NetOpcode.PickupRequest), $"ground={groundObjectId}", Time.GetUtcNow());
        await _bot.SendZoneAsync(
            NetOpcode.PickupRequest,
            NetCodec.EncodePickupRequest(new PickupRequestNetMsg { GroundObjectId = groundObjectId }),
            ct).ConfigureAwait(false);
    }
}