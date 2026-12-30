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

    static PacketEnvelope Visual(int bytes) =>
        new()
        {
            Opcode = NetOpcode.MagicSkillUse,
            Payload = new byte[Math.Max(1, bytes - PacketEnvelope.HeaderSize)]
        };

    [Fact]
    public void Reliable_combat_visual_is_not_dropped_above_soft_limit()
    {
        var mailbox = Mailbox();
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Frame(NetOpcode.SystemMessage, Soft)));
        Assert.Equal(MailboxAdmit.Dropped, mailbox.TryAppend(Visual(400), forceMailboxReliable: false));
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Visual(400), forceMailboxReliable: true));
        var drained = new List<PacketEnvelope>();
        mailbox.Take(drained);
        Assert.Single(drained, f => f.Opcode == NetOpcode.MagicSkillUse);
    }

    [Fact]
    public void Combat_reliable_over_hard_limit_is_dropped_not_rejected()
    {
        var mailbox = Mailbox();
        for (int i = 0; i < 40; i++)
            mailbox.TryAppend(Frame(NetOpcode.SocialAction, 400));
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Frame(NetOpcode.SystemMessage, Soft)));
        Assert.Equal(MailboxAdmit.Dropped, mailbox.TryAppend(Visual(Hard), forceMailboxReliable: true));
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Frame(NetOpcode.CreatureSay, 32)));
    }

    [Fact]
    public void Batch_continues_after_dropped_combat_reliable()
    {
        var mailbox = Mailbox();
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Frame(NetOpcode.SystemMessage, Soft)));
        var batch = new[]
        {
            new MailboxFrame(Visual(Hard), ForceMailboxReliable: true),
            new MailboxFrame(Frame(NetOpcode.CreatureSay, 32))
        };
        Assert.NotEqual(MailboxAdmit.Rejected, mailbox.TryAdmitBatch(batch, forceWholeBatch: false));
        var drained = new List<PacketEnvelope>();
        mailbox.Take(drained);
        Assert.DoesNotContain(drained, f => f.Opcode == NetOpcode.MagicSkillUse);
        Assert.Contains(drained, f => f.Opcode == NetOpcode.CreatureSay);
    }

    static PacketEnvelope Frame(ushort opcode, int totalBytes) =>
        new() { Opcode = opcode, Payload = new byte[Math.Max(1, totalBytes - PacketEnvelope.HeaderSize)] };
}