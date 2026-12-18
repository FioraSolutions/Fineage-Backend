namespace Fineage.Security.Behavior;

/// <summary>Non-blocking handoff from the Zone simulation thread. Implementations must not block gameplay.</summary>
public interface IBehavioralGameplayPublisher
{
    bool TryPublish(in BehavioralGameplayEvent gameplayEvent);

    BehavioralIngestionCounters Counters { get; }
}