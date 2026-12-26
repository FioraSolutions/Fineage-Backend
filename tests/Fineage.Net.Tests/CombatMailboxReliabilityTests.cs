using Fineage.Net.Contract;
using Fineage.Net.Host;
using Xunit;

namespace Fineage.Net.Tests;

/// <summary>BE-6 (#1426): combat visuals flagged reliable in the mailbox.</summary>
public sealed class CombatMailboxReliabilityTests
{
    const int Soft = 2 * 1024;
    const int Hard = 16 * 1024;

    static OutboundMailbox Mailbox() => new(maxFrames: 4096, maxBytes: Soft, connectionId: 1, endpoint: "combat-mailbox", hardBytes: Hard);

    static PacketEnvelope Visual(int bytes, bool reliable) =>
        new()
        {
            Opcode = NetOpcode.MagicSkillUse,
            Payload = new byte[Math.Max(1, bytes - PacketEnvelope.HeaderSize)],
            ForceMailboxReliable = reliable
        };

    [Fact]
    public void Reliable_combat_visual_is_not_dropped_above_soft_limit()
    {
        var mailbox = Mailbox();
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Frame(NetOpcode.SystemMessage, Soft)));
        Assert.Equal(MailboxAdmit.Dropped, mailbox.TryAppend(Visual(400, reliable: false)));
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Visual(400, reliable: true)));
        var drained = new List<PacketEnvelope>();
        mailbox.Take(drained);
        Assert.Contains(drained, f => f.Opcode == NetOpcode.MagicSkillUse && f.ForceMailboxReliable);
    }

    [Fact]
    public void Combat_reliable_mailbox_rejection_does_not_imply_spawn_disconnect_opcode()
    {
        Assert.False(OutboundSendFailurePolicy.DisconnectOnMailboxRejection(NetOpcode.MagicSkillUse));
        Assert.False(OutboundSendFailurePolicy.DisconnectOnMailboxRejection(NetOpcode.TargetSelected));
        Assert.True(OutboundSendFailurePolicy.DisconnectOnMailboxRejection(NetOpcode.EntityDespawn));
    }

    static PacketEnvelope Frame(ushort opcode, int totalBytes) =>
        new() { Opcode = opcode, Payload = new byte[Math.Max(1, totalBytes - PacketEnvelope.HeaderSize)] };
}