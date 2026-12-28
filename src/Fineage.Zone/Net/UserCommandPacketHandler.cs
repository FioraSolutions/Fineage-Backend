using Fineage.Net.Contract;
using Fineage.Net.Host;
using Fineage.Zone.World;

namespace Fineage.Zone.Net;

/// <summary>Retail <c>RequestBypassUserCmd</c> (0xaa). The body is one command id.</summary>
public sealed class UserCommandPacketHandler
{
    readonly ZoneWorld _world;

    public UserCommandPacketHandler(ZoneWorld world)
    {
        _world = world ?? throw new ArgumentNullException(nameof(world));
    }

    public async Task OnBypassAsync(
        NetConnection conn,
        ZoneSession zoneSession,
        PacketEnvelope envelope,
        CancellationToken ct)
    {
        if (!conn.HelloCompleted)
            throw new InvalidOperationException("hello_required");

        var req = NetCodec.DecodeBypassUserCmd(envelope.Payload);
        string? error = await _world.ExecuteAsync(
            zoneSession,
            new UserCommandCommand(req.CommandId),
            ct).ConfigureAwait(false);
        if (error != null)
            ZoneGameplayIngressRefusal.LogUserCommandRefused(zoneSession, req.CommandId, error);
    }
}
