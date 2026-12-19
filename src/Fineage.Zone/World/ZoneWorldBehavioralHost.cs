using Fineage.Security.Behavior;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    BehavioralObservationPipeline? _behavioralPipeline;

    /// <summary>Starts bounded behavioral observe-only ingestion when enabled at the composition root.</summary>
    public void UseBehavioralObservationFromEnvironment()
    {
        if (!BehavioralObservationSettings.IsEnabledFromEnvironment())
            return;
        var pipeline = new BehavioralObservationPipeline();
        pipeline.Start();
        UseBehavioralObservation(pipeline);
        _behavioralPipeline = pipeline;
    }

    void StopBehavioralObservation()
    {
        _behavioralPublisher = null;
        _behavioralPipeline?.Dispose();
        _behavioralPipeline = null;
    }
}