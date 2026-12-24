using Fineage.Net.Contract;
using Fineage.Net.Host;
using Fineage.Protocol;
using Xunit;

namespace Fineage.Net.Tests;

public sealed class StatusUpdateMailboxMergeTests
{
    const int Hp = InterludeStatus.CurHp;
    const int Mp = InterludeStatus.CurMp;

    [Fact]
    public void Hp_sequence_coalesced_on_connection_keeps_newest_hp()
    {
        var mailbox = Mailbox();
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Status(7, (Hp, 80))));
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Status(7, (Hp, 30))));
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Status(7, (Mp, 5))));

        var drained = Take(mailbox);
        var update = Assert.Single(drained);
        var attrs = Attrs(update);
        Assert.Equal(30, attrs[Hp]);
        Assert.Equal(5, attrs[Mp]);
    }

    [Fact]
    public void Skill_cost_hp_plus_mp_only_preserves_hp_is_skill_cost()
    {
        var mailbox = Mailbox();
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Status(7, (Hp, 90), hpIsSkillCost: true)));
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Status(7, (Mp, 3))));

        var update = Assert.Single(Take(mailbox));
        Assert.True(Decode(update).HpIsSkillCost);
        Assert.Equal(90, Attrs(update)[Hp]);
    }

    [Fact]
    public void Skill_cost_hp_plus_damage_hp_stay_separate_frames()
    {
        var mailbox = Mailbox();
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Status(7, (Hp, 90), hpIsSkillCost: true)));
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Status(7, (Hp, 70))));

        var drained = Take(mailbox);
        Assert.Equal(2, drained.Count);
        Assert.True(Decode(drained[0]).HpIsSkillCost);
        Assert.False(Decode(drained[1]).HpIsSkillCost);
        Assert.Equal(90, Attrs(drained[0])[Hp]);
        Assert.Equal(70, Attrs(drained[1])[Hp]);
    }

    [Fact]
    public void Two_skill_cost_hp_updates_merge_with_flag_true()
    {
        var mailbox = Mailbox();
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Status(7, (Hp, 90), hpIsSkillCost: true)));
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Status(7, (Hp, 88), hpIsSkillCost: true)));

        var update = Assert.Single(Take(mailbox));
        Assert.True(Decode(update).HpIsSkillCost);
        Assert.Equal(88, Attrs(update)[Hp]);
    }

    static OutboundMailbox Mailbox() =>
        new(maxFrames: 4096, maxBytes: 64 * 1024, connectionId: 9, endpoint: "status-merge", hardBytes: 256 * 1024);

    static List<PacketEnvelope> Take(OutboundMailbox mailbox)
    {
        var drained = new List<PacketEnvelope>();
        mailbox.Take(drained);
        return drained;
    }

    static PacketEnvelope Status(ulong entity, (int Id, int Value) attribute, bool hpIsSkillCost = false) => new()
    {
        Opcode = NetOpcode.StatusUpdate,
        Payload = NetCodec.EncodeStatusUpdate(new StatusUpdateNetMsg
        {
            EntityValue = entity,
            EntityGeneration = 1,
            AttributeIds = [attribute.Id],
            Values = [attribute.Value],
            HpIsSkillCost = hpIsSkillCost
        })
    };

    static StatusUpdateNetMsg Decode(PacketEnvelope frame) => NetCodec.DecodeStatusUpdate(frame.Payload);

    static Dictionary<int, int> Attrs(PacketEnvelope frame) =>
        Decode(frame).AttributeIds.Zip(Decode(frame).Values).ToDictionary(p => p.First, p => p.Second);
}