using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Oracle;
using Fineage.QaBots.Scenarios;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Motors;

/// <summary>Walk toward hunt anchors when combat targets are not in client AOI.</summary>
public static class QaHuntApproach
{
    public const int TargetPickRange = FightMotor.MeleePickRange;
    public const int MaxNpcAnchorApproach2d = 8_000;

    public static bool HasAttackTargetInRange(QaActionChannel channel, int? fightNpcTemplateId, int maxRange = TargetPickRange) =>
        channel.Motors.Protocol.TryPickAttackTarget(fightNpcTemplateId, maxRange, out int _);

    public static async Task<MoveResult> MoveTowardHuntAsync(
        QaBehaviorContext ctx,
        QaActionChannel channel,
        int? fightNpcTemplateId,
        CancellationToken ct)
    {
        QaWorldSnapshot snap = channel.Motors.Protocol.Observe();
        if (!TryResolveApproachMoveStep(ctx, snap, fightNpcTemplateId, out int stepX, out int stepY, out int stepZ, out int anchorX, out int anchorY, out int anchorZ))
            return MoveResult.Arrived("already at hunt approach anchor");

        int dist2d = MotorGeometry.Distance2d(snap.X, snap.Y, stepX, stepY);
        string plan = $"hop {stepX},{stepY},{stepZ} (dist={dist2d}) toward anchor {anchorX},{anchorY},{anchorZ} from {snap.X},{snap.Y},{snap.Z}";
        MoveResult result = await channel.Motors.MoveApproachHopAsync(stepX, stepY, stepZ, ct).ConfigureAwait(false);
        if (result.Kind is not MoveResultKind.Arrived)
        {
            channel.Trace.Record(
                "hunt_approach",
                "move_fail",
                $"{plan} -> {result.Kind}: {result.Detail}",
                channel.Time.GetUtcNow());
        }

        return result;
    }

    public static bool TryResolveApproachMoveStep(
        QaBehaviorContext ctx,
        QaWorldSnapshot snap,
        int? fightNpcTemplateId,
        out int stepX,
        out int stepY,
        out int stepZ,
        out int anchorX,
        out int anchorY,
        out int anchorZ)
    {
        (anchorX, anchorY, anchorZ) = ResolveApproachAnchor(ctx, snap, fightNpcTemplateId);
        stepX = anchorX;
        stepY = anchorY;
        stepZ = anchorZ;

        if (MotorGeometry.IsArrived(snap.X, snap.Y, snap.Z, anchorX, anchorY, anchorZ))
            return false;

        QaFailedMoveCoordinateIgnore? failedMoves = ctx.Channel is QaActionChannel qaChannel
            ? qaChannel.FailedMoveCoordinates
            : null;
        TimeProvider? time = ctx.Channel is QaActionChannel qaTime ? qaTime.Time : null;

        if (QaGeoEngine.TryResolveForwardPathStep(
                snap.X,
                snap.Y,
                snap.Z,
                anchorX,
                anchorY,
                anchorZ,
                out stepX,
                out stepY,
                out stepZ,
                failedMoveCoordinates: failedMoves,
                time: time))
        {
            return !MotorGeometry.IsArrived(snap.X, snap.Y, snap.Z, stepX, stepY, stepZ);
        }

        if (TryResolveExitPolylineStep(snap, anchorX, anchorY, anchorZ, failedMoves, time, out stepX, out stepY, out stepZ))
            return true;

        stepX = anchorX;
        stepY = anchorY;
        stepZ = QaGeoEngine.SnapGroundZ(anchorX, anchorY, anchorZ);
        return !MotorGeometry.IsArrived(snap.X, snap.Y, snap.Z, stepX, stepY, stepZ);
    }

    static bool TryResolveExitPolylineStep(
        QaWorldSnapshot snap,
        int ultimateX,
        int ultimateY,
        int ultimateZ,
        QaFailedMoveCoordinateIgnore? failedMoves,
        TimeProvider? time,
        out int stepX,
        out int stepY,
        out int stepZ)
    {
        stepX = stepY = stepZ = 0;
        IReadOnlyList<StarterTempleExits.Waypoint> legs =
            ElvenVillageExits.IsInsideElvenVillagePeace(snap.X, snap.Y, snap.Z)
                ? ElvenVillageExits.ResolveApproachWaypoints(snap.X, snap.Y, snap.Z, ultimateX, ultimateY, ultimateZ)
                : StarterTempleExits.ResolveApproachWaypoints(snap.X, snap.Y, snap.Z, ultimateX, ultimateY, ultimateZ);
        TimeProvider clock = time ?? TimeProvider.System;
        foreach (StarterTempleExits.Waypoint leg in legs)
        {
            if (failedMoves?.IsIgnored(leg.X, leg.Y, clock) == true)
                continue;
            stepZ = QaGeoEngine.SnapGroundZ(leg.X, leg.Y, leg.Z);
            if (MotorGeometry.IsArrived(snap.X, snap.Y, snap.Z, leg.X, leg.Y, stepZ))
                continue;
            stepX = leg.X;
            stepY = leg.Y;
            return true;
        }

        return false;
    }

    public static (int X, int Y, int Z) ResolveApproachAnchor(
        QaBehaviorContext ctx,
        QaWorldSnapshot snap,
        int? fightNpcTemplateId)
    {
        string? groundId = ctx.CurrentStep?.HuntingGroundId
            ?? ctx.Scenario.HuntingGroundId;
        QaFailedMoveCoordinateIgnore? failedMoves = ctx.Channel is QaActionChannel qaChannel
            ? qaChannel.FailedMoveCoordinates
            : null;
        TimeProvider? time = ctx.Channel is QaActionChannel qaTime ? qaTime.Time : null;
        ResolvedHuntTarget hunt = HuntingGroundSelector.ResolveHuntTarget(
            snap.X,
            snap.Y,
            snap.Z,
            snap.Level,
            groundId,
            failedMoves,
            time,
            ctx.AutonomousState.PeaceZoneExit);

        int anchorX = hunt.AnchorX;
        int anchorY = hunt.AnchorY;
        int anchorZ = hunt.AnchorZ;

        if (fightNpcTemplateId is > 0
            && QaNpcAnchorCatalog.TryGet(fightNpcTemplateId.Value, out int nx, out int ny, out int nz)
            && MotorGeometry.Distance2d(snap.X, snap.Y, nx, ny) <= MaxNpcAnchorApproach2d
            && MotorGeometry.Distance2d(snap.X, snap.Y, nx, ny)
            < MotorGeometry.Distance2d(snap.X, snap.Y, anchorX, anchorY))
        {
            anchorX = nx;
            anchorY = ny;
            anchorZ = nz;
        }

        return (anchorX, anchorY, anchorZ);
    }
}