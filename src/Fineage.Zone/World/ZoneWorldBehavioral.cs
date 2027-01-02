using Fineage.Game.AntiBot;
using Fineage.Security.Behavior;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    IBehavioralGameplayPublisher? _behavioralPublisher;

    public void UseBehavioralObservation(IBehavioralGameplayPublisher publisher)
    {
        ArgumentNullException.ThrowIfNull(publisher);
        using (_affinity.Step())
            _behavioralPublisher = publisher;
    }

    internal IBehavioralGameplayPublisher? BehavioralPublisher => _behavioralPublisher;

    void RecordBehavioral(ZoneSession session, BehavioralGameplayEventKind kind, int auxObjectId = 0)
    {
        if (_behavioralPublisher is null || session.ObjectId <= 0)
            return;
        if (!_byId.TryGetValue(session.ObjectId, out var entity))
            return;

        var ev = BehavioralGameplayEvent.Create(
            NowUnixMs(),
            session.ObjectId,
            session.Account,
            kind,
            entity.X,
            entity.Y,
            entity.Z,
            auxObjectId,
            _activeMapId);
        _behavioralPublisher.TryPublish(ev);
    }

    void RecordBehavioralMove(ZoneSession session, int destX, int destY, int destZ)
    {
        RecordAntiBotMove(session, destX, destY);
        if (_behavioralPublisher is null || session.ObjectId <= 0)
            return;

        var ev = BehavioralGameplayEvent.Create(
            NowUnixMs(),
            session.ObjectId,
            session.Account,
            BehavioralGameplayEventKind.MoveStart,
            destX,
            destY,
            destZ,
            mapId: _activeMapId);
        _behavioralPublisher.TryPublish(ev);
    }

    void RecordBehavioralAttack(ZoneSession session, int targetObjectId)
    {
        RecordAntiBotAction(session, BotSuspicionActionKind.Attack, targetObjectId);
        if (_behavioralPublisher is null || session.ObjectId <= 0)
            return;
        RecordBehavioral(session, BehavioralGameplayEventKind.AttackIntent, targetObjectId);
    }
}