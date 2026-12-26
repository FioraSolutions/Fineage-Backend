using Fineage.Net.Contract;
using Fineage.Net.Host;
using Xunit;

namespace Fineage.Net.Tests;

/// <summary>BE-9.3 (#1426): burst credit survives until <see cref="OutboundMailbox.ReleaseInflight"/>.</summary>
public sealed class OutboundMailboxBurstCreditTests
{
    const int Soft = 4 * 1024;
    const int Hard = 16 * 1024;

    static OutboundMailbox Mailbox() => new(maxFrames: 4096, maxBytes: Soft, connectionId: 9, endpoint: "burst-credit", hardBytes: Hard);

    static PacketEnvelope Frame(ushort opcode, int totalBytes) =>
        new() { Opcode = opcode, Payload = new byte[Math.Max(1, totalBytes - PacketEnvelope.HeaderSize)] };

    [Fact]
    public void Normal_frame_is_accepted_while_burst_is_in_flight()
    {
        var mailbox = Mailbox();
        int burstSize = Hard + 4 * 1024;
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Frame(NetOpcode.EntitySpawn, burstSize)));
        var taken = mailbox.Take([]);
        Assert.True(taken.Bytes > Hard);

        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Frame(NetOpcode.SystemMessage, 2 * 1024)));
        Assert.True(mailbox.HeldBytes <= Hard + burstSize);
    }

    [Fact]
    public void Second_batch_accepted_while_over_hard_burst_is_queued_or_in_flight()
    {
        var mailbox = new OutboundMailbox(maxFrames: 4096, maxBytes: Soft, connectionId: 2, endpoint: "burst-second", hardBytes: Hard);
        int burstSize = Hard + 8 * 1024;
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAdmitBatch([Frame(NetOpcode.EntitySpawn, burstSize)], forceWholeBatch: false));
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAdmitBatch([Frame(NetOpcode.SystemMessage, 4 * 1024)], forceWholeBatch: false));

        var drained = new List<PacketEnvelope>();
        MailboxTaken taken = mailbox.Take(drained);
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Frame(NetOpcode.SystemMessage, 1024)));

        mailbox.ReleaseInflight(taken.Frames, taken.Bytes);
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Frame(NetOpcode.SystemMessage, 1024)));
    }

    [Fact]
    public void Burst_credit_releases_after_ReleaseInflight()
    {
        var mailbox = Mailbox();
        int burstSize = Hard + 8 * 1024;
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Frame(NetOpcode.EntitySpawn, burstSize)));
        var taken = mailbox.Take([]);
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Frame(NetOpcode.SystemMessage, 2 * 1024)));
        mailbox.ReleaseInflight(taken.Frames, taken.Bytes);
        Assert.Equal(MailboxAdmit.Rejected, mailbox.TryAppend(Frame(NetOpcode.SystemMessage, Hard)));
    }

    [Fact]
    public void Held_bytes_never_exceed_burst_plus_one_hard_limit()
    {
        var mailbox = Mailbox();
        int burstSize = Hard + 8 * 1024;
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Frame(NetOpcode.EntitySpawn, burstSize)));
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Frame(NetOpcode.SystemMessage, Hard)));
        Assert.Equal(MailboxAdmit.Rejected, mailbox.TryAppend(Frame(NetOpcode.SystemMessage, 1024)));
        Assert.True(mailbox.HeldBytes <= burstSize + Hard);
    }
}