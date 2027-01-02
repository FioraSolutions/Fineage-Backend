using Fineage.LoadTest.Travel;
using Fineage.QaBots.Navigation;

namespace Fineage.QaBots.Sdk;

public sealed class QaWorldRouteGatekeeperTravel(QaActionChannel channel, TimeSpan budget) : IWorldRouteGatekeeperTravel
{
    public async Task<bool> TryGatekeeperTravelAsync(MacroGatekeeperEdge edge, int quotedAdenaFee, CancellationToken ct)
    {
        var expected = new TeleportDestination(
            edge.GatekeeperNpcId,
            edge.TeleportList,
            edge.DestinationId,
            "",
            edge.DestX,
            edge.DestY,
            edge.DestZ);
        var result = await channel.GatekeeperTravelAsync(
            edge.GatekeeperNpcId,
            edge.TeleportList,
            edge.DestinationId,
            expected,
            quotedAdenaFee,
            budget,
            ct);
        return result is QaActionResult.Ok;
    }
}