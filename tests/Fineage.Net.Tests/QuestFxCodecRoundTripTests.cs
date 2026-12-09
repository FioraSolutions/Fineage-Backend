using Fineage.Net.Contract;
using Xunit;

namespace Fineage.Net.Tests;

public sealed class QuestFxCodecRoundTripTests
{
    [Fact]
    public void Quest_direction_round_trips()
    {
        var msg = new QuestDirectionNetMsg { QuestId = 1, Show = true, X = -84436, Y = 242793, Z = -3729 };
        var again = NetCodec.DecodeQuestDirection(NetCodec.EncodeQuestDirection(msg));
        Assert.Equal(1, again.QuestId);
        Assert.True(again.Show);
        Assert.Equal(-84436, again.X);
    }

    [Fact]
    public void Show_quest_mark_round_trips()
    {
        var payload = NetCodec.EncodeShowQuestMark(new ShowQuestMarkNetMsg { QuestId = 255 });
        Assert.Equal(4, payload.Length);
        Assert.Equal(255, NetCodec.DecodeShowQuestMark(payload).QuestId);
    }

    [Fact]
    public void Compass_zone_round_trips()
    {
        var payload = NetCodec.EncodeCompassZone(new CompassZoneNetMsg { ZoneCode = 12 });
        Assert.Equal(4, payload.Length);
        Assert.Equal(12, NetCodec.DecodeCompassZone(payload).ZoneCode);
    }
}
