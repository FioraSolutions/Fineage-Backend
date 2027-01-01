using Fineage.LoadTest.Bot;
using Fineage.LoadTest.Models;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Xunit;

namespace Fineage.LoadTest.Tests;

public sealed class BotSessionPickupGateTests
{
    [Fact]
    public async Task Zone_write_allows_at_most_two_pickup_packets_per_object_across_loops()
    {
        int wire = 0;
        var load = new LoadScenario { Name = "pickup-gate", BotCount = 1 };
        var bot = new FineageBotClient(load, 0, new BotStats(), new BotPeerDirectory())
        {
            TestZoneWriteSink = (opcode, _, _) =>
            {
                if (opcode == NetOpcode.PickupRequest)
                    wire++;
                return Task.CompletedTask;
            },
        };
        const int itemId = 1_162_021;
        byte[] payload = NetCodec.EncodePickupRequest(new PickupRequestNetMsg { GroundObjectId = itemId });

        for (int slice = 0; slice < 8; slice++)
        {
            for (int attempt = 0; attempt < 6; attempt++)
                await bot.SendZoneAsync(NetOpcode.PickupRequest, payload, CancellationToken.None);
        }

        Assert.Equal(BotSessionPickupGate.MaxSendsPerGroundObject, wire);
        Assert.Equal(BotSessionPickupGate.MaxSendsPerGroundObject, bot.SessionPickupGate.WireSendCount(itemId));
        Assert.True(bot.SessionPickupGate.IsBlocked(itemId, DateTimeOffset.UtcNow));
    }
}