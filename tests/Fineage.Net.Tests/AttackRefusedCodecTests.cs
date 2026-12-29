using Fineage.Net.Contract;
using Xunit;

namespace Fineage.Net.Tests;

public sealed class AttackRefusedCodecTests
{
    [Fact]
    public void AttackRefused_roundtrips()
    {
        var msg = new AttackRefusedNetMsg { TargetObjectId = 42, Forced = 1, AttackActive = 0 };
        var back = NetCodec.DecodeAttackRefused(NetCodec.EncodeAttackRefused(msg));
        Assert.Equal(msg.TargetObjectId, back.TargetObjectId);
        Assert.Equal(msg.Forced, back.Forced);
        Assert.Equal(msg.AttackActive, back.AttackActive);
    }

    [Fact]
    public void Opcode_is_0x0345()
    {
        Assert.Equal((ushort)0x0345, NetOpcode.AttackRefused);
    }
}