using Fineage.QaBots.Navigation;
using Fineage.QaBots.Oracle;
using Fineage.Zone.Geo;

namespace Fineage.QaBots.Motors;

public sealed class MoveToMotor
{
    public static readonly TimeSpan FailureBackoff = TimeSpan.FromMilliseconds(750);

    readonly IMotorProtocol _protocol;
    readonly IWorldRouteGatekeeperTravel? _worldGatekeepers;
    readonly StuckPositionLog _stuckLog;
    readonly StuckLocationTracker? _hotspotTracker;
    readonly HashSet<(int X, int Y, int Z)> _skippedWaypoints = [];
    readonly Dictionary<(int X, int Y, int Z), int> _waypointFailures = [];
    public const int MaxFailuresPerWaypoint = 2;

    public MoveToMotor(
        IMotorProtocol protocol,
        IWorldRouteGatekeeperTravel? worldGatekeepers = null,
        StuckPositionLog? stuckLog = null,
        StuckLocationTracker? hotspotTracker = null)
    {
        _protocol = protocol;
        _worldGatekeepers = worldGatekeepers;
        _stuckLog = stuckLog ?? new StuckPositionLog();
        _hotspotTracker = hotspotTracker;
    }

    public StuckPositionLog StuckLog => _stuckLog;

    /// <summary>One client move command toward a nearby geo/hunt hop (no multi-leg geo tour).</summary>
    public async Task<MoveResult> RunSingleHopAsync(int destX, int destY, int destZ, CancellationToken ct)
    {
        destZ = QaGeoEngine.SnapGroundZ(destX, destY, destZ);
        var snap = _protocol.Observe();
        if (_protocol.IsDisconnected)
            return MoveResult.Refused("zone session closed");
        if (snap.MaxHp > 0 && snap.CurHp <= 0)
            return MoveResult.Dead();
        if (MotorGeometry.IsArrived(snap.X, snap.Y, snap.Z, destX, destY, destZ))
            return MoveResult.Arrived("already within arrival tolerance");
        if (_protocol.FailedMoveCoordinates.IsIgnored(destX, destY, _protocol.Time))
        {
            await _protocol.DelayAsync(FailureBackoff, ct);
            return MoveResult.Blocked($"destination {destX},{destY} session-exhausted");
        }

        var result = await RunSingleLegAsync(destX, destY, destZ, ct, onInterrupted: null);
        if (result.Kind is not MoveResultKind.Arrived)
            await _protocol.DelayAsync(FailureBackoff, ct);
        return result;
    }

    public async Task<MoveResult> RunAsync(
        int destX,
        int destY,
        int destZ,
        CancellationToken ct,
        Func<CancellationToken, Task<MoveResult?>>? onInterrupted = null,
        bool allowWorldRouting = true)
    {
        destZ = QaGeoEngine.SnapGroundZ(destX, destY, destZ);
        var snap = _protocol.Observe();
        if (_protocol.IsDisconnected)
            return MoveResult.Refused("zone session closed");

        if (snap.MaxHp > 0 && snap.CurHp <= 0)
            return MoveResult.Dead();

        if (MotorGeometry.IsArrived(snap.X, snap.Y, snap.Z, destX, destY, destZ))
            return MoveResult.Arrived("already within arrival tolerance");

        if (_protocol.FailedMoveCoordinates.IsIgnored(destX, destY, _protocol.Time))
        {
            MoveResult? alternate = await TryRunAlternateDestinationAsync(snap, destX, destY, destZ, ct, onInterrupted);
            if (alternate is not null)
                return alternate;
            await _protocol.DelayAsync(FailureBackoff, ct);
            return MoveResult.Blocked($"destination {destX},{destY} session-exhausted");
        }

        GeoEngine? geo = QaGeoEngine.Instance;
        if (geo is null)
            return await RunDirectLegsAsync(destX, destY, destZ, ct, onInterrupted);

        if (allowWorldRouting
            && _worldGatekeepers is not null
            && WorldRouteExecutor.ShouldAttemptWorldRoute(geo, snap.X, snap.Y, destX, destY))
        {
            var worldPlanner = new WorldRoutePlanner(geo);
            WorldRoutePlan worldPlan = worldPlanner.Plan(
                snap.X,
                snap.Y,
                snap.Z,
                destX,
                destY,
                destZ,
                snap.Inventory.Adena,
                snap.Level);
            if (worldPlan.Status == WorldRoutePlanStatus.Found)
            {
                var executor = new WorldRouteExecutor(_protocol, _worldGatekeepers, _hotspotTracker);
                MoveResult worldMove = await executor.RunPlanAsync(worldPlan, ct);
                if (worldMove.Kind == MoveResultKind.Arrived)
                    return worldMove;
                _hotspotTracker?.RecordStuck(
                    snap.X,
                    snap.Y,
                    snap.Z,
                    worldMove.Detail ?? "world_route_failed");
            }
        }

        var goal = PathGoal.Point(destX, destY, destZ);
        var navigation = new QaNavigationMotor(goal);
        navigation.StuckReported += report =>
        {
            string detail =
                $"{report.Reason} leg={report.LegDestX},{report.LegDestY} idx={report.WaypointIndex}"
                + (report.MoveCheckClaimedClear ? " movecheck_clear_server_reject" : "");
            _stuckLog.Record(report.X, report.Y, report.Z, detail);
            _hotspotTracker?.RecordStuck(report.X, report.Y, report.Z, report.Reason, at: _protocol.Time.GetUtcNow());
        };

        var unstuck = new UnstuckLadder();
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            snap = _protocol.Observe();
            if (MotorGeometry.IsArrived(snap.X, snap.Y, snap.Z, destX, destY, destZ))
                return MoveResult.Arrived("path follower");

            if (!await navigation.EnsureRouteAsync(snap.X, snap.Y, snap.Z, goal, ct))
            {
                _hotspotTracker?.RecordStuck(snap.X, snap.Y, snap.Z, "no geo route", at: _protocol.Time.GetUtcNow());
                MoveResult? alternate = await TryRunAlternateDestinationAsync(snap, destX, destY, destZ, ct, onInterrupted);
                if (alternate is not null)
                    return alternate;

                MoveResult direct = await RunDirectLegsAsync(destX, destY, destZ, ct, onInterrupted);
                if (direct.Kind == MoveResultKind.Arrived)
                    return direct;

                MarkDestinationFailed(destX, destY, destZ);
                await _protocol.DelayAsync(FailureBackoff, ct);
                return MoveResult.Blocked("no geo route");
            }

            if (!navigation.TryGetNextLeg(snap.X, snap.Y, snap.Z, out int legX, out int legY, out int legZ))
                return MoveResult.Arrived("path follower");

            if (IsWaypointExhausted(legX, legY, legZ))
            {
                navigation.OnLegFailed(snap.X, snap.Y, snap.Z, legX, legY, legZ, "waypoint exhausted", geo, _protocol.Time);
                continue;
            }

            var legResult = await RunSingleLegAsync(legX, legY, legZ, ct, onInterrupted);
            snap = _protocol.Observe();
            if (legResult.Kind == MoveResultKind.Arrived)
            {
                ClearWaypointFailure(legX, legY, legZ);
                navigation.Follower.ResetProgressClock();
                _hotspotTracker?.NotifyRecovered();
                continue;
            }

            if (legResult.Kind is MoveResultKind.Blocked or MoveResultKind.Refused)
            {
                navigation.OnLegFailed(snap.X, snap.Y, snap.Z, legX, legY, legZ, legResult.Detail, geo, _protocol.Time);
                if (navigation.HandleStuck(snap.X, snap.Y, snap.Z, _protocol.Time, geo))
                {
                    var unstuckResult = await RunUnstuckStepAsync(unstuck, destX, destY, destZ, snap, ct, onInterrupted, navigation);
                    unstuck.Advance();
                    if (unstuckResult is not null)
                        return unstuckResult;
                }

                if (RegisterWaypointFailure(legX, legY, legZ))
                    continue;
            }

            if (legResult.Kind is not MoveResultKind.Arrived)
                await _protocol.DelayAsync(FailureBackoff, ct);
            return legResult;
        }
    }

    void MarkDestinationFailed(int x, int y, int z)
    {
        _protocol.FailedMoveCoordinates.Ignore(x, y, _protocol.Time);
        RegisterWaypointFailure(x, y, z);
    }

    async Task<MoveResult?> TryRunAlternateDestinationAsync(
        Sdk.QaWorldSnapshot snap,
        int failedDestX,
        int failedDestY,
        int failedDestZ,
        CancellationToken ct,
        Func<CancellationToken, Task<MoveResult?>>? onInterrupted)
    {
        _protocol.FailedMoveCoordinates.Ignore(failedDestX, failedDestY, _protocol.Time);
        var goal = PathGoal.Point(failedDestX, failedDestY, failedDestZ);
        GeoEngine? geo = QaGeoEngine.Instance;
        if (geo is null)
            return null;
        var plan = new PathPlanner(geo).Plan(snap.X, snap.Y, snap.Z, goal);
        if (plan.Status != PathPlanStatus.Found)
            return null;
        foreach (var node in plan.Waypoints.Skip(1))
        {
            int nodeZ = QaGeoEngine.SnapGroundZ(node.X, node.Y, node.Z);
            if (_protocol.FailedMoveCoordinates.IsIgnored(node.X, node.Y, _protocol.Time))
                continue;
            if (node.X == failedDestX && node.Y == failedDestY)
                continue;
            if (IsWaypointExhausted(node.X, node.Y, nodeZ))
                continue;
            return await RunAsync(node.X, node.Y, nodeZ, ct, onInterrupted);
        }

        return null;
    }

    bool IsWaypointExhausted(int x, int y, int z) =>
        _waypointFailures.GetValueOrDefault((x, y, z)) >= MaxFailuresPerWaypoint
        || _skippedWaypoints.Contains((x, y, z));

    bool RegisterWaypointFailure(int x, int y, int z)
    {
        var key = (x, y, z);
        int count = _waypointFailures.GetValueOrDefault(key) + 1;
        _waypointFailures[key] = count;
        if (count >= MaxFailuresPerWaypoint)
        {
            _skippedWaypoints.Add(key);
            _protocol.FailedMoveCoordinates.Ignore(x, y, _protocol.Time);
            return true;
        }

        return false;
    }

    void ClearWaypointFailure(int x, int y, int z) => _waypointFailures.Remove((x, y, z));

    static bool IsGeoNodeCloseEnough(int x, int y, int z, int nodeX, int nodeY, int nodeZ) =>
        MotorGeometry.IsArrived(x, y, z, nodeX, nodeY, nodeZ)
        || MotorGeometry.Distance2d(x, y, nodeX, nodeY) <= MotorGeometry.ArrivalRadiusXy * 3;

    static bool ProgressedToward(int fromX, int fromY, int nowX, int nowY, int destX, int destY)
    {
        int before = MotorGeometry.Distance2d(fromX, fromY, destX, destY);
        int after = MotorGeometry.Distance2d(nowX, nowY, destX, destY);
        return after + MotorGeometry.GeodataCellUnits < before;
    }

    async Task<MoveResult> RunSingleLegAsync(
        int destX,
        int destY,
        int destZ,
        CancellationToken ct,
        Func<CancellationToken, Task<MoveResult?>>? onInterrupted)
    {
        if (!await _protocol.SendStandAsync(ct))
            return MoveResult.Refused("failed to stand before move");

        var start = _protocol.Observe();
        if (MotorGeometry.IsArrived(start.X, start.Y, start.Z, destX, destY, destZ))
            return MoveResult.Arrived();

        int distance = MotorGeometry.Distance2d(start.X, start.Y, destX, destY);
        double timeoutSeconds = MotorGeometry.ComputeMoveTimeoutSeconds(distance, _protocol.MoveSpeed);
        DateTimeOffset deadline = _protocol.Time.GetUtcNow() + TimeSpan.FromSeconds(timeoutSeconds);

        var ladder = new UnstuckLadder();
        var detour = new DetourTracker();
        while (_protocol.Time.GetUtcNow() < deadline)
        {
            ct.ThrowIfCancellationRequested();
            _protocol.NoteObservationFrames();

            if (_protocol.PollIncomingAttack(out _))
            {
                if (onInterrupted is not null && await onInterrupted(ct) is { } defense)
                    return defense;
                return MoveResult.Interrupted("attacked during move");
            }

            var now = _protocol.Observe();
            if (now.MaxHp > 0 && now.CurHp <= 0)
                return MoveResult.Dead();

            if (MotorGeometry.IsArrived(now.X, now.Y, now.Z, destX, destY, destZ))
                return MoveResult.Arrived();

            var (segX, segY) = MotorGeometry.StepToward(
                now.X,
                now.Y,
                destX,
                destY,
                MotorGeometry.MaxMoveSegment2d);
            int segZ = QaGeoEngine.SnapGroundZ(segX, segY, destZ);
            if (detour.Sign != 0)
            {
                (int ox, int oy) = MotorGeometry.PerpendicularOffset(
                    now.X,
                    now.Y,
                    destX,
                    destY,
                    MotorGeometry.PositionCorrectionDetourOffset,
                    detour.Sign < 0);
                (segX, segY) = MotorGeometry.StepToward(now.X, now.Y, ox, oy, MotorGeometry.MaxMoveSegment2d);
            }

            var moveResult = await AttemptMoveWithStallDetectionAsync(
                now.X,
                now.Y,
                now.Z,
                segX,
                segY,
                segZ,
                deadline,
                ladder,
                ct,
                onInterrupted,
                detour);
            if (moveResult is not null)
                return moveResult;
        }

        var final = _protocol.Observe();
        if (MotorGeometry.IsArrived(final.X, final.Y, final.Z, destX, destY, destZ))
            return MoveResult.Arrived();

        string trace = MoveDiagnostics.BuildTrace(
            $"move {destX},{destY},{destZ}",
            "timeout",
            legs: 0,
            start.X, start.Y, start.Z,
            final.X, final.Y, final.Z);
        return MoveResult.Blocked("move timed out", trace);
    }

    async Task<MoveResult?> AttemptMoveWithStallDetectionAsync(
        int startX,
        int startY,
        int startZ,
        int destX,
        int destY,
        int destZ,
        DateTimeOffset legDeadline,
        UnstuckLadder ladder,
        CancellationToken ct,
        Func<CancellationToken, Task<MoveResult?>>? onInterrupted,
        DetourTracker detour)
    {
        int moveMark = _protocol.FrameCount;
        int legs = 0;
        var send = await _protocol.SendMoveAsync(destX, destY, destZ, ct);
        if (send == SendMoveOutcome.Refused)
        {
            if (_protocol.ContainsRejectAfter(moveMark, out string? code))
                return MoveResult.Refused(code ?? "move rejected");
            return MoveResult.Refused("move refused");
        }

        DateTimeOffset correctionDeadline = _protocol.Time.GetUtcNow() + TimeSpan.FromMilliseconds(800);
        while (_protocol.Time.GetUtcNow() < correctionDeadline)
        {
            ct.ThrowIfCancellationRequested();
            _protocol.NoteObservationFrames();
            var afterSend = _protocol.Observe();
            if (_protocol.ContainsPositionCorrectionAfter(moveMark))
            {
                int progress = MotorGeometry.Distance2d(startX, startY, afterSend.X, afterSend.Y);
                if (progress < MotorGeometry.GeodataCellUnits)
                {
                    detour.Sign = detour.Sign switch
                    {
                        0 => 1,
                        1 => -1,
                        _ => 0,
                    };
                    return null;
                }

                break;
            }

            if (_protocol.ContainsMoveStateAfter(moveMark))
                break;
            await _protocol.DelayAsync(TimeSpan.FromMilliseconds(80), ct);
        }

        int stallBaselineX = startX;
        int stallBaselineY = startY;
        DateTimeOffset stallWindowStart = _protocol.Time.GetUtcNow();
        bool awaitingServer = true;

        while (_protocol.Time.GetUtcNow() < legDeadline)
        {
            ct.ThrowIfCancellationRequested();
            _protocol.NoteObservationFrames();

            if (_protocol.PollIncomingAttack(out _))
            {
                if (onInterrupted is not null && await onInterrupted(ct) is { } defense)
                    return defense;
                return MoveResult.Interrupted("attacked during move");
            }

            var pos = _protocol.Observe();
            if (pos.MaxHp > 0 && pos.CurHp <= 0)
                return MoveResult.Dead();

            if (MotorGeometry.IsArrived(pos.X, pos.Y, pos.Z, destX, destY, destZ))
                return MoveResult.Arrived();

            if (_protocol.ContainsMoveStateAfter(moveMark))
            {
                legs++;
                awaitingServer = false;
                stallBaselineX = pos.X;
                stallBaselineY = pos.Y;
                stallWindowStart = _protocol.Time.GetUtcNow();
                moveMark = _protocol.FrameCount;
            }

            int progress = MotorGeometry.Distance2d(stallBaselineX, stallBaselineY, pos.X, pos.Y);
            if (!awaitingServer &&
                _protocol.Time.GetUtcNow() - stallWindowStart >= TimeSpan.FromSeconds(3) &&
                progress < MotorGeometry.GeodataCellUnits)
            {
                _stuckLog.Record(pos.X, pos.Y, pos.Z, "stall<16u/3s");
                _hotspotTracker?.RecordStuck(pos.X, pos.Y, pos.Z, "stall<16u/3s", at: _protocol.Time.GetUtcNow());
                string trace = MoveDiagnostics.BuildTrace(
                    $"move {destX},{destY},{destZ}",
                    legs > 0 ? "move_state" : "none",
                    legs,
                    startX, startY, startZ,
                    pos.X, pos.Y, pos.Z);
                var unstuck = await RunUnstuckStepAsync(
                    ladder, destX, destY, destZ, pos, ct, onInterrupted);
                ladder.Advance();
                if (unstuck is not null)
                    return unstuck;
                return MoveResult.Blocked("movement stalled", trace);
            }

            if (awaitingServer && _protocol.Time.GetUtcNow() - stallWindowStart >= TimeSpan.FromSeconds(
                    MotorGeometry.ComputeMoveTimeoutSeconds(
                        MotorGeometry.Distance2d(pos.X, pos.Y, destX, destY),
                        _protocol.MoveSpeed)))
            {
                string trace = MoveDiagnostics.BuildTrace(
                    $"move {destX},{destY},{destZ}",
                    "no_server_answer",
                    legs,
                    startX, startY, startZ,
                    pos.X, pos.Y, pos.Z);
                return MoveResult.Blocked("no move acknowledgment", trace);
            }

            await _protocol.DelayAsync(TimeSpan.FromMilliseconds(100), ct);
        }

        return null;
    }

    async Task<MoveResult?> RunUnstuckStepAsync(
        UnstuckLadder ladder,
        int destX,
        int destY,
        int destZ,
        Sdk.QaWorldSnapshot pos,
        CancellationToken ct,
        Func<CancellationToken, Task<MoveResult?>>? onInterrupted,
        QaNavigationMotor? navigation = null)
    {
        switch (ladder.NextStep())
        {
            case UnstuckStepKind.Wait:
                await _protocol.DelayAsync(TimeSpan.FromSeconds(1.5), ct);
                return null;
            case UnstuckStepKind.AlternateWaypoint:
                {
                    if (QaGeoNavigation.TryPlanNextLeg(pos.X, pos.Y, pos.Z, PathGoal.Point(destX, destY, destZ), out int lx, out int ly, out int lz))
                        return await RunSingleLegAsync(lx, ly, lz, ct, onInterrupted);
                    navigation?.Follower.BacktrackOneWaypoint();
                    return null;
                }
            case UnstuckStepKind.UnstuckCommand:
                await _protocol.SendUnstuckAsync(ct);
                _stuckLog.Record(pos.X, pos.Y, pos.Z, "/unstuck");
                _hotspotTracker?.RecordStuck(pos.X, pos.Y, pos.Z, "/unstuck", at: _protocol.Time.GetUtcNow());
                return null;
            default:
                return null;
        }
    }

    async Task<MoveResult> RunDirectLegsAsync(
        int destX,
        int destY,
        int destZ,
        CancellationToken ct,
        Func<CancellationToken, Task<MoveResult?>>? onInterrupted)
    {
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var snap = _protocol.Observe();
            if (MotorGeometry.IsArrived(snap.X, snap.Y, snap.Z, destX, destY, destZ))
                return MoveResult.Arrived("direct legs");
            var leg = await RunSingleLegAsync(destX, destY, destZ, ct, onInterrupted);
            if (leg.Kind is not MoveResultKind.Arrived)
                return leg;
        }
    }

    sealed class DetourTracker
    {
        public int Sign;
    }
}