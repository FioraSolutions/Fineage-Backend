namespace Fineage.Game.AntiBot;

public sealed class BotSuspicionCharacterTelemetry
{
    public const int ActionTimestampCapacity = 48;
    public const int PathCellCapacity = 48;
    public const int MeaningfulIdleBreakMilliseconds = 10 * 60_000;
    public const long MarathonActiveMilliseconds = 16 * 60 * 60_000L;

    readonly BotSuspicionRingBuffer _actionTimes = new(ActionTimestampCapacity);
    readonly BotSuspicionRingBuffer _pathCells = new(PathCellCapacity);

    internal BotSuspicionCharacterTelemetry(int characterObjectId, string account, string ipKey, string subnetKey)
    {
        CharacterObjectId = characterObjectId;
        Account = account;
        ClientIpKey = ipKey;
        ClientSubnetKey = subnetKey;
    }

    public int CharacterObjectId { get; }
    public string Account { get; }
    public string ClientIpKey { get; }
    public string ClientSubnetKey { get; }

    public long SessionEnteredUnixMs { get; private set; }
    public long ActiveSegmentStartUnixMs { get; private set; }
    public long LastActionUnixMs { get; private set; }
    public int InstantSpawnReactionHits { get; internal set; }
    public int MultiboxSyncHits { get; internal set; }

    internal void OnSessionEnter(long unixMs)
    {
        SessionEnteredUnixMs = unixMs;
        ActiveSegmentStartUnixMs = unixMs;
        LastActionUnixMs = unixMs;
    }

    internal void NoteMove(int x, int y, long unixMs)
    {
        _pathCells.Add(BotSuspicionScorer.QuantizeCell(x, y));
        NoteActionTime(unixMs);
    }

    internal void NoteCombatAction(long unixMs)
    {
        NoteActionTime(unixMs);
    }

    void NoteActionTime(long unixMs)
    {
        if (LastActionUnixMs > 0 && unixMs - LastActionUnixMs > MeaningfulIdleBreakMilliseconds)
            ActiveSegmentStartUnixMs = unixMs;
        LastActionUnixMs = unixMs;
        _actionTimes.Add(unixMs);
    }

    internal void CopyActionTimes(List<long> destination) => _actionTimes.CopyTo(destination);

    internal void CopyPathCells(List<long> destination) => _pathCells.CopyTo(destination);

    internal long ContinuousActiveMilliseconds(long nowUnixMs) =>
        ActiveSegmentStartUnixMs > 0 ? Math.Max(0, nowUnixMs - ActiveSegmentStartUnixMs) : 0;
}