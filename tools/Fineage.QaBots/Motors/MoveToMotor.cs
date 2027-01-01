using Fineage.QaBots.Oracle;

namespace Fineage.QaBots.Motors;

public sealed class MoveToMotor
{
    public static readonly TimeSpan FailureBackoff = TimeSpan.FromMilliseconds(750);

    readonly IMotorProtocol _protocol;
    readonly StuckPositionLog _stuckLog;
    readonly HashSet<(int X, int Y, int Z)> _skippedWaypoints = [];
    readonly Dictionary<(int X, int Y, int Z), int> _waypointFailures = [];
    public const int MaxFailuresPerWaypoint = 2;

    public MoveToMotor(IMotorProtocol protocol, StuckPositionLog? stuckLog = null)
    {
        _protocol = protocol;
        _stuckLog = stuckLog ?? new StuckPositionLog();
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
        Func<CancellationToken, Task<MoveResult?>>? onInterrupted = null)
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

        if (IsWaypointExhausted(destX, destY, destZ)
            && QaGeoMovePlanner.TryPlanPath(snap.X, snap.Y, snap.Z, destX, destY, destZ) is { Count: > 1 } geoBypass)
        {
            MoveResult? bypass = await RunGeoPathAsync(geoBypass, snap, destX, destY, destZ, ct, onInterrupted);
            if (bypass is not null)
                return bypass;
        }

        var geoPath = QaGeoMovePlanner.TryPlanPath(snap.X, snap.Y, snap.Z, destX, destY, destZ);
        if (geoPath is { Count: > 1 })
        {
            MoveResult? geoResult = await RunGeoPathAsync(geoPath, snap, destX, destY, destZ, ct, onInterrupted);
            if (geoResult is not null)
                return geoResult;
        }

        var waypoints = StarterTempleExits.ResolveApproachWaypoints(snap.X, snap.Y, snap.Z, destX, destY, destZ);
        foreach (var wp in waypoints)
        {
            int wpZ = QaGeoEngine.SnapGroundZ(wp.X, wp.Y, wp.Z);
            if (_skippedWaypoints.Contains((wp.X, wp.Y, wpZ)) || IsWaypointExhausted(wp.X, wp.Y, wpZ))
                continue;

            var before = _protocol.Observe();
            int distBefore = MotorGeometry.Distance2d(before.X, before.Y, wp.X, wp.Y);
            var leg = await RunSingleLegAsync(wp.X, wp.Y, wpZ, ct, onInterrupted);
            if (leg.Kind == MoveResultKind.Arrived)
            {
                ClearWaypointFailure(wp.X, wp.Y, wpZ);
                continue;
            }

            var after = _protocol.Observe();
            int distAfter = MotorGeometry.Distance2d(after.X, after.Y, wp.X, wp.Y);
            if (distAfter >= distBefore - MotorGeometry.GeodataCellUnits)
            {
                if (RegisterWaypointFailure(wp.X, wp.Y, wpZ))
                    continue;
            }

            return leg;
        }

        if (IsWaypointExhausted(destX, destY, destZ)
            && QaGeoMovePlanner.TryPlanPath(snap.X, snap.Y, snap.Z, destX, destY, destZ) is { Count: > 1 } retryGeo)
        {
            snap = _protocol.Observe();
            MoveResult? retry = await RunGeoPathAsync(retryGeo, snap, destX, destY, destZ, ct, onInterrupted);
            if (retry is not null)
                return retry;
        }

        if (IsWaypointExhausted(destX, destY, destZ))
        {
            MarkDestinationFailed(destX, destY, destZ);
            MoveResult? alternate = await TryRunAlternateDestinationAsync(snap, destX, destY, destZ, ct, onInterrupted);
            if (alternate is not null)
                return alternate;
            await _protocol.DelayAsync(FailureBackoff, ct);
            return MoveResult.Blocked($"destination {destX},{destY} exhausted after repeated failures");
        }

        var final = await RunSingleLegAsync(destX, destY, destZ, ct, onInterrupted);
        if (final.Kind is not MoveResultKind.Arrived)
        {
            if (RegisterWaypointFailure(destX, destY, destZ))
            {
                snap = _protocol.Observe();
                if (QaGeoMovePlanner.TryPlanPath(snap.X, snap.Y, snap.Z, destX, destY, destZ) is { Count: > 1 } afterFailGeo)
                {
                    MoveResult? recovery = await RunGeoPathAsync(afterFailGeo, snap, destX, destY, destZ, ct, onInterrupted);
                    if (recovery is not null)
                        return recovery;
                }
            }
        }

        if (final.Kind is not MoveResultKind.Arrived)
            await _protocol.DelayAsync(FailureBackoff, ct);
        return final;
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
        var geoPath = QaGeoMovePlanner.TryPlanPath(snap.X, snap.Y, snap.Z, failedDestX, failedDestY, failedDestZ);
        if (geoPath is { Count: > 1 })
        {
            foreach (var node in geoPath.Skip(1))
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
        }

        IReadOnlyList<StarterTempleExits.Waypoint> waypoints = ElvenVillageExits.IsInsideElvenVillagePeace(snap.X, snap.Y, snap.Z)
            ? ElvenVillageExits.ResolveApproachWaypoints(snap.X, snap.Y, snap.Z, failedDestX, failedDestY, failedDestZ)
            : StarterTempleExits.ResolveApproachWaypoints(
                snap.X,
                snap.Y,
                snap.Z,
                failedDestX,
                failedDestY,
                failedDestZ);
        foreach (var wp in waypoints)
        {
            int wpZ = QaGeoEngine.SnapGroundZ(wp.X, wp.Y, wp.Z);
            if (_protocol.FailedMoveCoordinates.IsIgnored(wp.X, wp.Y, _protocol.Time))
                continue;
            if (IsWaypointExhausted(wp.X, wp.Y, wpZ))
                continue;
            return await RunAsync(wp.X, wp.Y, wpZ, ct, onInterrupted);
        }

        return null;
    }

    async Task<MoveResult?> RunGeoPathAsync(
        IReadOnlyList<(int X, int Y, int Z)> geoPath,
        Sdk.QaWorldSnapshot startSnap,
        int destX,
        int destY,
        int destZ,
        CancellationToken ct,
        Func<CancellationToken, Task<MoveResult?>>? onInterrupted)
    {
        MoveResult? lastLeg = null;
        var snap = startSnap;
        foreach (var node in geoPath.Skip(1))
        {
            int nodeZ = QaGeoEngine.SnapGroundZ(node.X, node.Y, node.Z);
            if (MotorGeometry.IsArrived(snap.X, snap.Y, snap.Z, node.X, node.Y, nodeZ))
                continue;
            if (IsWaypointExhausted(node.X, node.Y, nodeZ))
                continue;
            int legStartX = snap.X;
            int legStartY = snap.Y;
            lastLeg = await RunSingleLegAsync(node.X, node.Y, nodeZ, ct, onInterrupted);
            snap = _protocol.Observe();
            if (lastLeg.Kind is MoveResultKind.Arrived)
                continue;
            if (IsGeoNodeCloseEnough(snap.X, snap.Y, snap.Z, node.X, node.Y, nodeZ)
                || ProgressedToward(legStartX, legStartY, snap.X, snap.Y, node.X, node.Y))
                continue;
            if (RegisterWaypointFailure(node.X, node.Y, nodeZ))
                continue;
            return lastLeg;
        }

        snap = _protocol.Observe();
        if (MotorGeometry.IsArrived(snap.X, snap.Y, snap.Z, destX, destY, destZ))
            return MoveResult.Arrived("geo path");

        if (IsWaypointExhausted(destX, destY, destZ))
            return null;

        lastLeg = await RunSingleLegAsync(destX, destY, destZ, ct, onInterrupted);
        return lastLeg;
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
        Func<CancellationToken, Task<MoveResult?>>? onInterrupted)
    {
        switch (ladder.NextStep())
        {
            case UnstuckStepKind.Wait:
                await _protocol.DelayAsync(TimeSpan.FromSeconds(1.5), ct);
                return null;
            case UnstuckStepKind.AlternateWaypoint:
                {
                    var wp = StarterTempleExits.NextForwardExitWaypoint(pos.X, pos.Y, pos.Z, destX, destY, destZ);
                    if (wp is { } forward)
                        return await RunSingleLegAsync(forward.X, forward.Y, forward.Z, ct, onInterrupted);
                    return null;
                }
            case UnstuckStepKind.UnstuckCommand:
                await _protocol.SendUnstuckAsync(ct);
                _stuckLog.Record(pos.X, pos.Y, pos.Z, "/unstuck");
                return null;
            default:
                return null;
        }
    }

    sealed class DetourTracker
    {
        public int Sign;
    }
}