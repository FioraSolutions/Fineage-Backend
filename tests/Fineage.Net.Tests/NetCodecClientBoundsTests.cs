using System.Buffers.Binary;
using Fineage.Net.Contract;
using Xunit;

namespace Fineage.Net.Tests;

/// <summary>Client-originated decode bounds (#1193): reject before allocating huge collections.</summary>
public sealed class NetCodecClientBoundsTests
{
    [Fact]
    public void RequestBuyItem_rejects_negative_line_count()
    {
        byte[] payload = new byte[12];
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(0), 1);
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(4), 2);
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(8), -1);
        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => NetCodec.DecodeRequestBuyItem(payload));
        Assert.Contains("items count", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RequestBuyItem_rejects_oversized_line_count_before_large_allocation()
    {
        byte[] payload = new byte[12];
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(0), 1);
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(4), 2);
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(8), NetCodecLimits.MaxShopRequestLines + 1);
        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => NetCodec.DecodeRequestBuyItem(payload));
        Assert.Contains("exceeds max", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Auth_rejects_oversized_account_string()
    {
        string longAccount = new string('a', NetCodecLimits.MaxAuthAccountUtf8Bytes + 1);
        byte[] payload = NetCodec.EncodeAuth(new AuthMsg { Account = longAccount, Password = "ok", RegisterIfMissing = false });
        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => NetCodec.DecodeAuth(payload));
        Assert.Contains("exceeds max", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Fuzzed_shop_prefixes_only_throw_defined_codec_errors()
    {
        string?[] allowedPrefixes = ["RequestBuyItem:", "truncated", "exceeds max", "is negative"];
        var rng = new Random(1193);
        for (int i = 0; i < 2000; i++)
        {
            int len = rng.Next(0, 48);
            byte[] blob = new byte[len];
            rng.NextBytes(blob);
            try
            {
                _ = NetCodec.DecodeRequestBuyItem(blob);
            }
            catch (InvalidOperationException ex)
            {
                Assert.True(
                    allowedPrefixes.Any(p => ex.Message.Contains(p, StringComparison.Ordinal)),
                    ex.Message);
            }
        }
    }
}