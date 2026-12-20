namespace Fineage.Security.Gameplay;

/// <summary>Explicit overflow and throughput counters for bounded gameplay security ingestion.</summary>
public sealed class GameplaySecurityIngestionCounters
{
    long _accepted;
    long _droppedFull;
    long _processed;

    public long Accepted => Interlocked.Read(ref _accepted);
    public long DroppedFull => Interlocked.Read(ref _droppedFull);
    public long Processed => Interlocked.Read(ref _processed);

    internal void RecordAccepted() => Interlocked.Increment(ref _accepted);

    internal void RecordDroppedFull() => Interlocked.Increment(ref _droppedFull);

    internal void RecordProcessed() => Interlocked.Increment(ref _processed);
}