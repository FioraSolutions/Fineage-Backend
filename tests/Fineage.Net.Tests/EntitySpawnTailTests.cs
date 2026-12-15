using Fineage.Net.Contract;
using Xunit;

namespace Fineage.Net.Tests;

/// <summary>
/// EntitySpawn hand/speed tail (#1291): rhand, lhand and mAtkSpd are mandatory — the encoder always writes
/// all three, so a frame that stops short of them is a contract violation and must be rejected with the
/// packet name and the offset. Decoding it as "no hands" and then reading mAtkSpd from the rhand bytes
/// would silently report a weapon as a cast speed.
/// </summary>
public sealed class EntitySpawnTailTests
{
    static EntitySpawnMsg Npc() => new()
    {
        EntityValue = 9,
        EntityGeneration = 1,
        Kind = EntityKindNet.Npc,
        Name = "Berros",
        TemplateId = 30217,
        Level = 20,
        MaxHp = 400,
        CurHp = 400,
        PAtkSpd = 300,
        Rhand = 276, // Elven Bow
        Lhand = 20,  // Buckler
        MAtkSpd = 333
    };

    [Fact]
    public void Hands_and_cast_speed_round_trip()
    {
        var back = NetCodec.DecodeEntitySpawn(NetCodec.EncodeEntitySpawn(Npc()));
        Assert.Equal(276, back.Rhand);
        Assert.Equal(20, back.Lhand);
        Assert.Equal(333, back.MAtkSpd);
    }

    /// <summary>
    /// The frame the issue is about: cut right after rhand, so lhand and mAtkSpd are missing. Before the
    /// fix the lhand/mAtkSpd guard skipped the hands and mAtkSpd was read from the rhand bytes, returning
    /// a "valid" spawn with MAtkSpd == 276.
    /// </summary>
    [Fact]
    public void Frame_cut_after_rhand_is_rejected_with_the_packet_name_and_offset()
    {
        byte[] full = NetCodec.EncodeEntitySpawn(Npc());
        var ex = Assert.Throws<InvalidOperationException>(
            () => NetCodec.DecodeEntitySpawn(full.AsSpan(0, full.Length - 8)));
        Assert.Contains("EntitySpawn", ex.Message, StringComparison.Ordinal);
        Assert.Contains("offset", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Frame_cut_before_the_hands_is_rejected()
    {
        byte[] full = NetCodec.EncodeEntitySpawn(Npc());
        var ex = Assert.Throws<InvalidOperationException>(
            () => NetCodec.DecodeEntitySpawn(full.AsSpan(0, full.Length - 12)));
        Assert.Contains("EntitySpawn", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Frame_cut_inside_the_cast_speed_is_rejected()
    {
        byte[] full = NetCodec.EncodeEntitySpawn(Npc());
        var ex = Assert.Throws<InvalidOperationException>(
            () => NetCodec.DecodeEntitySpawn(full.AsSpan(0, full.Length - 4)));
        Assert.Contains("EntitySpawn", ex.Message, StringComparison.Ordinal);
    }
}
