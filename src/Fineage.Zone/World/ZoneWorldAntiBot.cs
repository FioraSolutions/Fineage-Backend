using Fineage.Game.AntiBot;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    BotSuspicionTelemetryHub? _botSuspicion;

    public void UseBotSuspicionTelemetry(BotSuspicionTelemetryHub hub)
    {
        ArgumentNullException.ThrowIfNull(hub);
        using (_affinity.Step())
            _botSuspicion = hub;
    }

    internal BotSuspicionTelemetryHub? BotSuspicion => _botSuspicion;

    public IReadOnlyList<BotSuspicionSnapshot> GetBotSuspicionFlaggedSnapshots(int minScore, int limit)
    {
        if (_botSuspicion is null)
            return Array.Empty<BotSuspicionSnapshot>();
        return _botSuspicion.GetFlaggedSnapshots(minScore, limit, NowUnixMs());
    }

    static BotSuspicionSessionContext AntiBotContext(ZoneSession session) =>
        new(session.ObjectId, session.Account, session.ClientIpKey, session.ClientSubnetKey);

    void RecordAntiBotMove(ZoneSession session, int x, int y)
    {
        if (_botSuspicion is null || session.ObjectId <= 0)
            return;
        _botSuspicion.RecordMove(AntiBotContext(session), x, y, NowUnixMs());
    }

    void RecordAntiBotAction(ZoneSession session, BotSuspicionActionKind kind, int targetObjectId = 0)
    {
        if (_botSuspicion is null || session.ObjectId <= 0)
            return;
        _botSuspicion.RecordAction(AntiBotContext(session), kind, NowUnixMs(), targetObjectId);
    }

    void RecordAntiBotSessionEnter(ZoneSession session)
    {
        if (_botSuspicion is null || session.ObjectId <= 0)
            return;
        _botSuspicion.OnSessionEnter(AntiBotContext(session), NowUnixMs());
    }

    void RecordAntiBotSessionLeave(ZoneSession session)
    {
        if (_botSuspicion is null || session.ObjectId <= 0)
            return;
        _botSuspicion.OnSessionLeave(session.ObjectId);
    }

    void RecordAntiBotMobSpawned(int objectId) =>
        _botSuspicion?.RecordMobSpawned(objectId, NowUnixMs());

    void RecordAntiBotMobDespawned(int objectId) =>
        _botSuspicion?.RecordMobDespawned(objectId);

    void PulseAntiBotSessions(long nowUnixMs)
    {
        if (_botSuspicion is null)
            return;
        foreach (var player in _inWorldPlayers)
        {
            if (player.Session?.ObjectId is int id and > 0)
                _botSuspicion.SessionPulse(id, nowUnixMs);
        }
    }
}