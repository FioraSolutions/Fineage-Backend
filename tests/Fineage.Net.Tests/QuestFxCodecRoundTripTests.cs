using Fineage.Net.Contract;
using Xunit;

namespace Fineage.Net.Tests;

public sealed class QuestFxCodecRoundTripTests
{
    [Fact]
    public void Quest_direction_round_trips()
    {
        var msg = new QuestDirectionNetMsg { QuestId = 1, Show = true, X = -84436, Y = 242793, Z = -3729 };
        var payload = NetCodec.EncodeQuestDirection(msg);
        Assert.Equal((byte)1, payload[4]);
        var again = NetCodec.DecodeQuestDirection(payload);
        Assert.Equal(1, again.QuestId);
        Assert.True(again.Show);
        Assert.Equal(-84436, again.X);
    }

    [Fact]
    public void Quest_direction_remove_round_trips()
    {
        var msg = new QuestDirectionNetMsg { QuestId = 0, Show = false, X = -71424, Y = 258336, Z = -3109 };
        var payload = NetCodec.EncodeQuestDirection(msg);
        Assert.Equal((byte)0, payload[4]);
        var again = NetCodec.DecodeQuestDirection(payload);
        Assert.False(again.Show);
        Assert.Equal((-71424, 258336, -3109), (again.X, again.Y, again.Z));
    }

    [Fact]
    public void Show_quest_mark_round_trips()
    {
        var payload = NetCodec.EncodeShowQuestMark(new ShowQuestMarkNetMsg { QuestId = 255 });
        Assert.Equal(4, payload.Length);
        Assert.Equal(255, NetCodec.DecodeShowQuestMark(payload).QuestId);
    }
}
