using Fineage.Net.Contract;
using Fineage.Net.Host;
using Xunit;

namespace Fineage.Net.Tests;

/// <summary>BE-9.3 (#1426): burst credit survives until <see cref="OutboundMailbox.ReleaseInflight"/>.</summary>
public sealed class OutboundMailboxBurstCreditTests
{
    const int Soft = 4 * 1024;
    const int Hard = 16 * 1024;

    static OutboundMailbox Mailbox(int soft = Soft, int hard = Hard, int maxFrames = 4096) =>
        new(maxFrames: maxFrames, maxBytes: soft, connectionId: 9, endpoint: "burst-credit", hardBytes: hard);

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
    public void Partial_ReleaseInflight_shrinks_burst_credit_incrementally()
    {
        var mailbox = Mailbox();
        int burstSize = Hard + 4 * 1024;
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Frame(NetOpcode.EntitySpawn, burstSize)));
        var taken = mailbox.Take([]);
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Frame(NetOpcode.SystemMessage, 2 * 1024)));

        int half = taken.Bytes / 2;
        mailbox.ReleaseInflight(0, half);
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Frame(NetOpcode.SystemMessage, 1024)));

        mailbox.ReleaseInflight(taken.Frames, taken.Bytes - half);
        Assert.Equal(MailboxAdmit.Rejected, mailbox.TryAppend(Frame(NetOpcode.SystemMessage, Hard)));
    }

    [Fact]
    public void Many_small_frames_over_hard_frame_limit_receive_burst_credit()
    {
        const int hard = 120;
        const int tiny = PacketEnvelope.HeaderSize + 1;
        const int frameCap = 8;
        var mailbox = Mailbox(soft: hard, hard: hard, maxFrames: frameCap);
        var burst = new List<PacketEnvelope>(frameCap + 2);
        for (int i = 0; i < frameCap + 2; i++)
            burst.Add(Frame(NetOpcode.EntitySpawn, tiny));
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAdmitBatch(burst, forceWholeBatch: true));
        Assert.True(mailbox.QueuedFrames > frameCap);
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Frame(NetOpcode.SystemMessage, tiny)));
    }

    [Fact]
    public void ForceWholeBatch_on_nonempty_mailbox_receives_burst_credit()
    {
        var mailbox = Mailbox();
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Frame(NetOpcode.SystemMessage, Soft / 2)));
        int burstSize = Hard + 4 * 1024;
        Assert.Equal(
            MailboxAdmit.Accepted,
            mailbox.TryAdmitBatch([Frame(NetOpcode.EntitySpawn, burstSize)], forceWholeBatch: true));
        Assert.True(mailbox.HeldBytes > Hard);
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Frame(NetOpcode.SystemMessage, 1024)));
    }

    [Fact]
    public void Burst_credit_cleared_when_mailbox_empties()
    {
        var mailbox = Mailbox();
        int burstSize = Hard + 4 * 1024;
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Frame(NetOpcode.EntitySpawn, burstSize)));
        MailboxTaken taken = mailbox.Take([]);
        mailbox.ReleaseInflight(taken.Frames, taken.Bytes);
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Frame(NetOpcode.SystemMessage, Soft / 2)));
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