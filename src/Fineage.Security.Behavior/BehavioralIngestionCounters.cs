namespace Fineage.Security.Behavior;

/// <summary>Explicit overflow and throughput counters for bounded ingestion.</summary>
public sealed class BehavioralIngestionCounters
{
    long _accepted;
    long _droppedFull;
    long _processed;
    long _charactersTracked;

    public long Accepted => Interlocked.Read(ref _accepted);
    public long DroppedFull => Interlocked.Read(ref _droppedFull);
    public long Processed => Interlocked.Read(ref _processed);
    public long CharactersTracked => Interlocked.Read(ref _charactersTracked);

    internal void RecordAccepted() => Interlocked.Increment(ref _accepted);

    internal void RecordDroppedFull() => Interlocked.Increment(ref _droppedFull);

    internal void RecordProcessed() => Interlocked.Increment(ref _processed);

    internal void SetCharactersTracked(int count) => Interlocked.Exchange(ref _charactersTracked, count);
}