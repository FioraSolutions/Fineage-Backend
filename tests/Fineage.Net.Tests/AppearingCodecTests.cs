using Fineage.Net.Contract;
using Xunit;

namespace Fineage.Net.Tests;

public sealed class AppearingCodecTests
{
    [Fact]
    public void Appearing_round_trips_empty_payload()
    {
        byte[] encoded = NetCodec.EncodeAppearing();
        Assert.Empty(encoded);
        NetCodec.DecodeAppearing(encoded);
    }

    [Fact]
    public void Appearing_rejects_non_empty_payload()
    {
        var ex = Assert.Throws<FormatException>(() => NetCodec.DecodeAppearing([0x01]));
        Assert.Contains("empty", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Appearing_opcode_is_retail_0x30_and_unused_in_contract()
    {
        Assert.Equal(0x0030, NetOpcode.Appearing);
        Assert.Equal(0x000F, NetOpcode.RequestItemList);
        Assert.NotEqual(NetOpcode.Appearing, NetOpcode.UserInfo);
    }
}