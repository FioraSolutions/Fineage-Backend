using Fineage.LoadTest.Bot;
using Fineage.LoadTest.Models;
using Fineage.QaBots.Sdk;
using Xunit;

namespace Fineage.QaBots.Tests;

/// <summary>
/// Simulated respawn/teleport path must ack with retail <see cref="NetOpcode.Appearing"/>.
/// </summary>
public sealed class ReviveAppearingSimulatedTests
{
    [Fact]
    public async Task Complete_client_teleport_appearing_increments_send_count_even_without_zone_socket()
    {
        var load = new LoadScenario { Name = "appearing-sim", BotCount = 1 };
        var bot = new FineageBotClient(load, 0, new BotStats { BotId = 0 }, new BotPeerDirectory());
        InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            bot.CompleteClientTeleportAppearingAsync(CancellationToken.None, "revive_to_village"));
        Assert.Contains("zone not connected", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, bot.ClientAppearingSendCount);
    }

}