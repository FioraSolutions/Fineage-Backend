using Fineage.QaBots.Motors;
using Fineage.QaBots.Oracle;
using Fineage.Zone.Geo;

namespace Fineage.QaBots.Navigation;

/// <summary>Runs a <see cref="WorldRoutePlan"/> using local geo walks and optional gatekeeper teleports.</summary>
public sealed class WorldRouteExecutor
{
    readonly IMotorProtocol _protocol;
    readonly IWorldRouteGatekeeperTravel? _gatekeepers;
    readonly StuckLocationTracker? _hotspotTracker;

    public WorldRouteExecutor(
        IMotorProtocol protocol,
        IWorldRouteGatekeeperTravel? gatekeepers,
        StuckLocationTracker? hotspotTracker = null)
    {
        _protocol = protocol;
        _gatekeepers = gatekeepers;
        _hotspotTracker = hotspotTracker;
    }

    public async Task<MoveResult> RunPlanAsync(WorldRoutePlan plan, CancellationToken ct)
    {
        if (plan.Status is not WorldRoutePlanStatus.Found)
        {
            var snap = _protocol.Observe();
            _hotspotTracker?.RecordStuck(snap.X, snap.Y, snap.Z, "world route not found", at: _protocol.Time.GetUtcNow());
            return MoveResult.Blocked("world route not found");
        }

        foreach (WorldRouteLeg leg in plan.Legs)
        {
            ct.ThrowIfCancellationRequested();
            switch (leg)
            {
                case WorldWalkRouteLeg walk:
                    {
                        var move = new MoveToMotor(_protocol, _gatekeepers, hotspotTracker: _hotspotTracker);
                        MoveResult r = await move.RunAsync(walk.X, walk.Y, walk.Z, ct, allowWorldRouting: false);
                        if (r.Kind != MoveResultKind.Arrived)
                            return r;
                        break;
                    }
                case WorldGatekeeperRouteLeg gk:
                    {
                        if (_gatekeepers is null)
                            return MoveResult.Blocked("gatekeeper leg without travel channel");
                        var approach = new MoveToMotor(_protocol, _gatekeepers, hotspotTracker: _hotspotTracker);
                        var spawnZ = QaGeoEngine.SnapGroundZ(gk.Edge.SpawnX, gk.Edge.SpawnY, gk.Edge.SpawnZ);
                        MoveResult approachResult = await approach.RunAsync(
                            gk.Edge.SpawnX,
                            gk.Edge.SpawnY,
                            spawnZ,
                            ct,
                            allowWorldRouting: false);
                        if (approachResult.Kind != MoveResultKind.Arrived)
                            return approachResult;
                        bool ok = await _gatekeepers.TryGatekeeperTravelAsync(gk.Edge, gk.QuotedAdenaFee, ct);
                        if (!ok)
                        {
                            var afterGk = _protocol.Observe();
                            _hotspotTracker?.RecordStuck(
                                afterGk.X,
                                afterGk.Y,
                                afterGk.Z,
                                "gatekeeper teleport failed",
                                at: _protocol.Time.GetUtcNow());
                            return MoveResult.Blocked("gatekeeper teleport failed");
                        }
                        break;
                    }
            }
        }

        return MoveResult.Arrived("world route");
    }

    public static bool ShouldAttemptWorldRoute(GeoEngine? geo, int ox, int oy, int tx, int ty)
    {
        if (geo is null)
            return false;
        return MotorGeometry.Distance2d(ox, oy, tx, ty) >= WorldRoutePlanner.MinWorldDistanceForMacro;
    }
}