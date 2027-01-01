using Fineage.Net.Contract;
using Xunit;

namespace Fineage.Net.Tests;

public sealed class ActionFailedCodecTests
{
    [Fact]
    public void ActionFailed_roundtrips_empty_payload()
    {
        var payload = NetCodec.EncodeActionFailed();
        Assert.Empty(payload);
        NetCodec.DecodeActionFailed(payload);
        Assert.Equal((ushort)0x034A, NetOpcode.ActionFailed);
    }
}