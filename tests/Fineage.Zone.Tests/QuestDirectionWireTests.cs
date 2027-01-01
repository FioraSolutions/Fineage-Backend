using Fineage.Net.Contract;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class QuestDirectionWireTests
{
    [Theory]
    [InlineData(QuestDirectionWire.MobiusShowRadarAdd, true, 1)]
    [InlineData(QuestDirectionWire.MobiusShowRadarDelete, false, 0)]
    public void Mobius_show_radar_maps_to_contract_show_and_wire_byte(int mobiusShowRadar, bool show, byte wireByte)
    {
        var msg = QuestDirectionWire.FromMobiusRadarControl(mobiusShowRadar, questId: 0, -71424, 258336, -3109);
        Assert.Equal(show, msg.Show);

        var encoded = NetCodec.EncodeQuestDirection(msg);
        Assert.Equal(wireByte, encoded[4]);
        var again = NetCodec.DecodeQuestDirection(encoded);
        Assert.Equal((msg.QuestId, msg.Show, msg.X, msg.Y, msg.Z), (again.QuestId, again.Show, again.X, again.Y, again.Z));
    }

    [Fact]
    public void Mobius_delete_at_origin_is_show_false_not_add()
    {
        var delete = QuestDirectionWire.FromMobiusRadarControl(
            QuestDirectionWire.MobiusShowRadarDelete, questId: 0, 0, 0, 0);
        Assert.False(delete.Show);
        Assert.Equal((0, 0, 0), (delete.X, delete.Y, delete.Z));

        var addAtOrigin = QuestDirectionWire.FromMobiusRadarControl(
            QuestDirectionWire.MobiusShowRadarAdd, questId: 0, 0, 0, 0);
        Assert.True(addAtOrigin.Show);
    }

    [Fact]
    public void Mobius_add_at_origin_remains_show_true()
    {
        var add = QuestDirectionWire.FromMobiusRadarControl(QuestDirectionWire.MobiusShowRadarAdd, questId: 0, 0, 0, 0);
        Assert.True(add.Show);
    }

    [Fact]
    public void Unknown_mobius_show_radar_is_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            QuestDirectionWire.ShowFromMobiusShowRadar(2));
    }
}