namespace Fineage.QaBots.Navigation;

/// <summary>Executes a gatekeeper macro leg against a live zone session.</summary>
public interface IWorldRouteGatekeeperTravel
{
    Task<bool> TryGatekeeperTravelAsync(MacroGatekeeperEdge edge, int quotedAdenaFee, CancellationToken ct);
}