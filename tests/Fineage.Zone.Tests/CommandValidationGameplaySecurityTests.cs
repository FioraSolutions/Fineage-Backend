using Fineage.Game;
using Fineage.Protocol;
using Fineage.Protocol.Security;
using Fineage.Security.Gameplay;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class CommandValidationGameplaySecurityTests
{
    const int Adena = 57;

    [Fact]
    public async Task FailValidation_publishes_command_reject_to_gameplay_security_pipeline()
    {
        var observer = new RecordingObserver();
        using var pipeline = new GameplaySecurityIngestionPipeline(observer, queueCapacity: 64);
        pipeline.Start();

        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        kit.World.UseGameplaySecurity(pipeline);
        var (session, player) = await kit.EnterAsync();
        player.Inventory!.Add(Adena, 3);

        string? error = await kit.World.TryDestroyItemAsync(session, objectId: 9_999_999, count: 1, CancellationToken.None);
        Assert.Equal(InventoryProtocol.NotOwned, error);
        Assert.True(SpinWaitUntil(() => observer.Events.Count >= 1, TimeSpan.FromSeconds(3)));
        Assert.Equal(GameplaySecurityEventKind.CommandRejected, observer.Events[0].Kind);
        Assert.Equal(InventoryProtocol.NotOwned, observer.Events[0].ReasonCode);
    }

    static bool SpinWaitUntil(Func<bool> predicate, TimeSpan timeout)
    {
        long deadline = Environment.TickCount64 + (long)timeout.TotalMilliseconds;
        while (Environment.TickCount64 < deadline)
        {
            if (predicate())
                return true;
            Thread.Sleep(10);
        }

        return predicate();
    }

    sealed class RecordingObserver : IGameplaySecurityObserver
    {
        public List<GameplaySecurityEvent> Events { get; } = [];
        readonly object _gate = new();

        public void OnGameplaySecurityEvent(in GameplaySecurityEvent securityEvent)
        {
            lock (_gate)
                Events.Add(securityEvent);
        }
    }
}