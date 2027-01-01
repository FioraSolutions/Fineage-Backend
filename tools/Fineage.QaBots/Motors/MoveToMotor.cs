namespace Fineage.QaBots.Motors;

public sealed class MoveToMotor
{
    readonly IMotorProtocol _protocol;
    readonly StuckPositionLog _stuckLog;

    public MoveToMotor(IMotorProtocol protocol, StuckPositionLog? stuckLog = null)
    {
        _protocol = protocol;
        _stuckLog = stuckLog ?? new StuckPositionLog();
    }

    public StuckPositionLog StuckLog => _stuckLog;

    public async Task<MoveResult> RunAsync(
        int destX,
        int destY,
        int destZ,
        CancellationToken ct,
        Func<CancellationToken, Task<MoveResult?>>? onInterrupted = null)
    {
        var snap = _protocol.Observe();
        if (_protocol.IsDisconnected)
            return MoveResult.Refused("zone session closed");

        if (snap.MaxHp > 0 && snap.CurHp <= 0)
            return MoveResult.Dead();

        if (MotorGeometry.IsArrived(snap.X, snap.Y, snap.Z, destX, destY, destZ))
            return MoveResult.Arrived("already within arrival tolerance");

        var waypoints = StarterTempleExits.ResolveApproachWaypoints(snap.X, snap.Y, snap.Z, destX, destY, destZ);
        foreach (var wp in waypoints)
        {
            var leg = await RunSingleLegAsync(wp.X, wp.Y, wp.Z, ct, onInterrupted);
            if (leg.Kind != MoveResultKind.Arrived)
                return leg;
        }

        return await RunSingleLegAsync(destX, destY, destZ, ct, onInterrupted);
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

            var moveResult = await AttemptMoveWithStallDetectionAsync(
                start.X, start.Y, start.Z,
                destX, destY, destZ,
                deadline,
                ladder,
                ct,
                onInterrupted);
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
        Func<CancellationToken, Task<MoveResult?>>? onInterrupted)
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
                    var wp = StarterTempleExits.TalkingIslandHumanTemple.FirstOrDefault();
                    if (wp is not null)
                        return await RunSingleLegAsync(wp.X, wp.Y, wp.Z, ct, onInterrupted);
                    return null;
                }
            case UnstuckStepKind.AlternateTarget:
                {
                    var alt = UnstuckLadder.JitterTarget(destX, destY, destZ, 1);
                    return await RunSingleLegAsync(alt.x, alt.y, alt.z, ct, onInterrupted);
                }
            case UnstuckStepKind.AlternateGround:
                {
                    var alt = UnstuckLadder.JitterTarget(destX, destY, destZ, 3);
                    return await RunSingleLegAsync(alt.x, alt.y, alt.z, ct, onInterrupted);
                }
            case UnstuckStepKind.UnstuckCommand:
                await _protocol.SendUnstuckAsync(ct);
                _stuckLog.Record(pos.X, pos.Y, pos.Z, "/unstuck");
                return null;
            default:
                return null;
        }
    }
}