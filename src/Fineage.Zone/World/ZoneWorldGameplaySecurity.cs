using Fineage.Protocol.Security;
using Fineage.Security.Gameplay;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    IGameplaySecurityPublisher? _gameplaySecurityPublisher;
    readonly Dictionary<int, GameplayMovementClientSample> _movementClientSamples = new();

    public void UseGameplaySecurity(IGameplaySecurityPublisher publisher)
    {
        ArgumentNullException.ThrowIfNull(publisher);
        using (_affinity.Step())
            _gameplaySecurityPublisher = publisher;
    }

    internal IGameplaySecurityPublisher? GameplaySecurityPublisher => _gameplaySecurityPublisher;

    void RecordGameplaySecurity(in GameplaySecurityEvent securityEvent)
    {
        _gameplaySecurityPublisher?.TryPublish(securityEvent);
    }

    void RecordGameplayCommandReject(
        ZoneSession session,
        string command,
        in CommandValidationResult result)
    {
        if (_gameplaySecurityPublisher is null || session.ObjectId <= 0 || result.IsOk)
            return;

        string reasonCode = result.WireCode ?? result.Reason.MetricTag();
        string detail = result.Message ?? result.Reason.MetricTag();
        RecordGameplaySecurity(new GameplaySecurityEvent(
            NowUnixMs(),
            session.ObjectId,
            session.Account,
            GameplaySecurityEventKind.CommandRejected,
            reasonCode: reasonCode,
            detail: $"{result.Reason.MetricTag()}: {detail}",
            command: command));
    }

    void ClearGameplayMovementSample(int objectId)
    {
        if (objectId > 0)
            _movementClientSamples.Remove(objectId);
    }

    void EvaluateGameplayMovementSecurity(
        ZoneSession session,
        ZoneEntity entity,
        int clientX,
        int clientY,
        int clientZ,
        int measuredDriftXy,
        int measuredDriftZ,
        double allowedDriftXy)
    {
        if (_gameplaySecurityPublisher is null || session.ObjectId <= 0)
            return;

        long now = NowUnixMs();
        if (GameplayMovementGuard.TryCreateExtremeDriftAnomaly(
                now,
                session.ObjectId,
                session.Account,
                entity.X,
                entity.Y,
                entity.Z,
                clientX,
                clientY,
                clientZ,
                measuredDriftXy,
                measuredDriftZ,
                allowedDriftXy,
                out GameplaySecurityEvent extreme))
        {
            RecordGameplaySecurity(extreme);
        }

        _movementClientSamples.TryGetValue(session.ObjectId, out GameplayMovementClientSample sample);
        float runSpeed = entity.RunSpeed > 0 ? entity.RunSpeed : DefaultRunSpeed;
        if (GameplayMovementGuard.TryCreateImpliedSpeedAnomaly(
                ref sample,
                now,
                session.ObjectId,
                session.Account,
                clientX,
                clientY,
                clientZ,
                runSpeed,
                Combat.ZoneCombat.MaxRunSpeed,
                out GameplaySecurityEvent speed))
        {
            RecordGameplaySecurity(speed);
        }

        _movementClientSamples[session.ObjectId] = sample;
    }

    void EvaluateGameplayCombatSecurity(
        ZoneSession session,
        int targetObjectId,
        int distanceXy,
        int attackReach,
        bool approachFailed)
    {
        if (_gameplaySecurityPublisher is null || session.ObjectId <= 0)
            return;

        if (GameplayCombatGuard.TryCreateAttackAnomaly(
                NowUnixMs(),
                session.ObjectId,
                session.Account,
                targetObjectId,
                distanceXy,
                attackReach,
                approachFailed,
                out GameplaySecurityEvent anomaly))
        {
            RecordGameplaySecurity(anomaly);
        }
    }
}