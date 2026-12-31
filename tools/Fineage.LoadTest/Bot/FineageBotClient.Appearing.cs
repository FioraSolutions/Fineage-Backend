using Fineage.Net.Contract;

namespace Fineage.LoadTest.Bot;

public sealed partial class FineageBotClient
{
    int _pendingClientAppearing;

    /// <summary>
    /// Retail completes <c>onTeleported</c> on <see cref="NetOpcode.Appearing"/>. Without it the zone keeps
    /// <c>ClientTeleportPending</c> and refuses NpcTalk and other actions with <c>teleport_pending</c> (#1598).
    /// </summary>
    async Task SendClientAppearingAsync(CancellationToken ct) =>
        await ZoneWriteAsync(NetOpcode.Appearing, NetCodec.EncodeAppearing(), ct).ConfigureAwait(false);

    void NoteSelfTeleportForAppearing(ushort opcode, ReadOnlySpan<byte> payload)
    {
        if (opcode != NetOpcode.TeleportToLocation || SelfObjectId == 0)
            return;
        var tp = NetCodec.DecodeTeleportToLocation(payload);
        if (tp.ObjectId == SelfObjectId)
            Interlocked.Exchange(ref _pendingClientAppearing, 1);
    }

    async Task FlushPendingClientAppearingAsync(CancellationToken ct)
    {
        if (Interlocked.Exchange(ref _pendingClientAppearing, 0) == 0)
            return;
        await SendClientAppearingAsync(ct).ConfigureAwait(false);
    }
}