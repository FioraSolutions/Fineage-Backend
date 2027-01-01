namespace Fineage.QaBots.Motors;

public sealed class StuckPositionLog
{
    readonly List<StuckRecord> _records = [];

    public IReadOnlyList<StuckRecord> Records => _records;

    public void Record(int x, int y, int z, string reason) =>
        _records.Add(new StuckRecord(x, y, z, reason, DateTimeOffset.UtcNow));
}

public readonly record struct StuckRecord(int X, int Y, int Z, string Reason, DateTimeOffset At);