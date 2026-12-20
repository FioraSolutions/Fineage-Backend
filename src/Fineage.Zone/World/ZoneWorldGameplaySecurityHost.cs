using Fineage.Security.Gameplay;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    GameplaySecurityIngestionPipeline? _gameplaySecurityPipeline;

    public void UseGameplaySecurityFromEnvironment()
    {
        if (!GameplaySecuritySettings.IsEnabledFromEnvironment())
            return;
        var pipeline = new GameplaySecurityIngestionPipeline();
        pipeline.Start();
        UseGameplaySecurity(pipeline);
        _gameplaySecurityPipeline = pipeline;
    }

    void StopGameplaySecurity()
    {
        _gameplaySecurityPublisher = null;
        _gameplaySecurityPipeline?.Dispose();
        _gameplaySecurityPipeline = null;
        _movementClientSamples.Clear();
    }
}