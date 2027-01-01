using Fineage.Net.Contract;
using Fineage.Net.Host;
using Fineage.Protocol.Telemetry;
using Fineage.Zone.World;

namespace Fineage.Zone.Net;

/// <summary>
/// Movement opcodes extracted from <see cref="NetZoneServer"/> (B2b / #353).
/// Knownlist spawn/despawn for a move is planned in the step that applies it and recorded on the world fan-out batch.
/// </summary>
public sealed class MovementPacketHandler
{
    readonly ZoneWorld _world;
    readonly Func<NetConnection, string, string, CancellationToken, Task> _reject;

    internal MovementPacketHandler(
        ZoneWorld world,
        Func<NetConnection, string, string, CancellationToken, Task> reject)
    {
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _reject = reject ?? throw new ArgumentNullException(nameof(reject));
    }

    readonly record struct MovePlan(string? Error, MoveRefusalKind RefusalKind, int X, int Y, int Z, bool Running);

    public async Task OnMoveAsync(
        NetConnection conn,
        ZoneSession zoneSession,
        EntityId self,
        PacketEnvelope envelope,
        CancellationToken ct)
    {
        RequireHello(conn);

        var move = NetCodec.DecodeMoveInput(envelope.Payload);
        var command = new MoveCommand(move.DestX, move.DestY, move.DestZ);
        var plan = await _world.ExecuteAroundAsync(zoneSession, command, apply =>
        {
            _world.BeginKnownlistDiff(zoneSession);
            try
            {
                string? error = apply();
                if (error == null)
                    _world.FanoutActiveKnownlistDiff(zoneSession);
                bool running = _world.TryGetEntityById(zoneSession.ObjectId, out var entity) && entity.Running;
                return new MovePlan(error, command.RefusalKind, command.ResultX, command.ResultY, command.ResultZ, running);
            }
            finally
            {
                _world.EndKnownlistDiff();
            }
        }, ct).ConfigureAwait(false);
        if (plan.Error == null)
            return;

        if (plan.RefusalKind is MoveRefusalKind.Immobilized or MoveRefusalKind.Sitting)
        {
            await conn.SendAsync(
                NetOpcode.MoveState,
                NetCodec.EncodeMoveState(new MoveStateMsg
                {
                    EntityValue = self.Value,
                    EntityGeneration = self.Generation,
                    OriginX = plan.X,
                    OriginY = plan.Y,
                    OriginZ = plan.Z,
                    DestX = plan.X,
                    DestY = plan.Y,
                    DestZ = plan.Z,
                    Running = plan.Running
                }),
                envelope.RequestSequence,
                ct).ConfigureAwait(false);
            await conn.SendAsync(NetOpcode.ActionFailed, NetCodec.EncodeActionFailed(), envelope.RequestSequence, ct)
                .ConfigureAwait(false);
            return;
        }

        await conn.SendAsync(
            NetOpcode.PositionCorrection,
            NetCodec.EncodePositionCorrection(new PositionCorrectionMsg
            {
                EntityValue = self.Value,
                EntityGeneration = self.Generation,
                X = plan.X,
                Y = plan.Y,
                Z = plan.Z
            }),
            envelope.RequestSequence,
            ct).ConfigureAwait(false);
    }

    public async Task OnValidatePositionAsync(
        NetConnection conn,
        ZoneSession zoneSession,
        EntityId self,
        PacketEnvelope envelope,
        CancellationToken ct)
    {
        var vp = NetCodec.DecodeValidatePosition(envelope.Payload);
        string? drift = await _world.ExecuteAsync(zoneSession, new ValidatePositionCommand(vp.X, vp.Y, vp.Z), ct)
            .ConfigureAwait(false);
        if (drift == null)
            return;

        Console.WriteLine(
            $"[zone] ValidatePosition {drift} obj={zoneSession.ObjectId} client={vp.X},{vp.Y},{vp.Z} server={zoneSession.X},{zoneSession.Y},{zoneSession.Z} -> PositionCorrection");
        await conn.SendAsync(
            NetOpcode.PositionCorrection,
            NetCodec.EncodePositionCorrection(new PositionCorrectionMsg
            {
                EntityValue = self.Value,
                EntityGeneration = self.Generation,
                X = zoneSession.X,
                Y = zoneSession.Y,
                Z = zoneSession.Z
            }),
            envelope.RequestSequence,
            ct).ConfigureAwait(false);
    }

    public async Task OnAppearingAsync(
        NetConnection conn,
        ZoneSession zoneSession,
        PacketEnvelope envelope,
        AppearingRateGate appearingRate,
        CancellationToken ct)
    {
        RequireHello(conn);

        if (!appearingRate.TryConsume())
        {
            FineageTelemetry.AppearingRateLimited.Add(1);
            return;
        }

        try
        {
            NetCodec.DecodeAppearing(envelope.Payload);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await _reject(conn, "handler_error", "Appearing payload is invalid.", ct).ConfigureAwait(false);
            return;
        }

        string? error = await _world.ExecuteAsync(zoneSession, new AppearingCommand(), ct).ConfigureAwait(false);
        if (error != null)
            await _reject(conn, error, "Appearing refused.", ct).ConfigureAwait(false);
    }

    public async Task OnStopMoveAsync(
        NetConnection conn,
        ZoneSession zoneSession,
        EntityId self,
        PacketEnvelope envelope,
        CancellationToken ct)
    {
        // Authoritative stop: correct to current session position.
        await _world.ExecuteAsync(zoneSession, new StopMoveCommand(), ct).ConfigureAwait(false);
        await conn.SendAsync(
            NetOpcode.PositionCorrection,
            NetCodec.EncodePositionCorrection(new PositionCorrectionMsg
            {
                EntityValue = self.Value,
                EntityGeneration = self.Generation,
                X = zoneSession.X,
                Y = zoneSession.Y,
                Z = zoneSession.Z
            }),
            envelope.RequestSequence,
            ct).ConfigureAwait(false);
    }

    static void RequireHello(NetConnection conn)
    {
        if (!conn.HelloCompleted)
            throw new InvalidOperationException("hello_required");
    }
}