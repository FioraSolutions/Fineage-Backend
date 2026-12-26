using Fineage.Net.Contract;
using Fineage.Net.Host;
using Fineage.Protocol;
using Xunit;

namespace Fineage.Net.Tests;

public sealed class StatusUpdateMailboxMergeTests
{
    const int Hp = InterludeStatus.CurHp;
    const int MaxHp = InterludeStatus.MaxHp;
    const int Mp = InterludeStatus.CurMp;
    const int MaxMp = InterludeStatus.MaxMp;

    [Fact]
    public void Hp_sequence_coalesced_on_connection_keeps_newest_hp()
    {
        var mailbox = Mailbox();
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Status(7, 1, (Hp, 80))));
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Status(7, 1, (Hp, 30))));
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Status(7, 1, (Mp, 5))));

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
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Status(7, 1, (Hp, 90), hpIsSkillCost: true)));
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Status(7, 1, (Mp, 3))));

        var update = Assert.Single(Take(mailbox));
        Assert.True(Decode(update).HpIsSkillCost);
        Assert.Equal(90, Attrs(update)[Hp]);
    }

    [Fact]
    public void Skill_then_damage_then_mp_merges_to_two_frames_on_one_connection()
    {
        var mailbox = Mailbox();
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Status(7, 1, (Hp, 90), hpIsSkillCost: true)));
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Status(7, 1, (Hp, 70))));
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Status(7, 1, (Mp, 5))));

        var drained = Take(mailbox);
        Assert.Equal(2, drained.Count);
        Assert.True(Decode(drained[0]).HpIsSkillCost);
        Assert.Equal(90, Attrs(drained[0])[Hp]);
        Assert.Equal(70, Attrs(drained[1])[Hp]);
        Assert.False(Decode(drained[1]).HpIsSkillCost);
        Assert.Equal(5, Attrs(drained[1])[Mp]);
    }

    [Fact]
    public void Skill_cost_hp_plus_damage_hp_stay_separate_frames()
    {
        var mailbox = Mailbox();
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Status(7, 1, (Hp, 90), hpIsSkillCost: true)));
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Status(7, 1, (Hp, 70))));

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
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Status(7, 1, (Hp, 90), hpIsSkillCost: true)));
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Status(7, 1, (Hp, 88), hpIsSkillCost: true)));

        var update = Assert.Single(Take(mailbox));
        Assert.True(Decode(update).HpIsSkillCost);
        Assert.Equal(88, Attrs(update)[Hp]);
    }

    [Fact]
    public void New_entity_generation_does_not_inherit_stale_hp_from_prior_generation()
    {
        var mailbox = Mailbox();
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Status(7, 1, (Hp, 0))));
        Take(mailbox);

        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Status(7, 2, (Mp, 6))));
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Status(7, 2, (Mp, 4))));
        var drained = Take(mailbox);
        var update = Assert.Single(drained);
        Assert.Equal(4, Attrs(update)[Mp]);
        Assert.DoesNotContain(Hp, Attrs(update).Keys);
        Assert.False(Decode(update).HpIsSkillCost);
    }

    [Fact]
    public void Refused_status_merge_preserves_fifo_order_with_older_open_move()
    {
        var mailbox = Mailbox();
        const ulong entityA = 0x100;
        const ulong entityB = 0x200;

        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Move(entityA, destX: 40)));
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Status(entityB, 1, (Hp, 90), hpIsSkillCost: true)));
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Status(entityB, 1, (Hp, 70))));

        var drained = Take(mailbox);
        Assert.Equal(new[] { NetOpcode.MoveState, NetOpcode.StatusUpdate, NetOpcode.StatusUpdate }, drained.Select(f => f.Opcode).ToArray());
        Assert.Equal(40, NetCodec.DecodeMoveState(drained[0].Payload).DestX);
        Assert.Equal(90, Attrs(drained[1])[Hp]);
        Assert.True(Decode(drained[1]).HpIsSkillCost);
        Assert.Equal(70, Attrs(drained[2])[Hp]);
    }

    [Fact]
    public void Heal_between_two_hp_drops_coalesces_to_newest_hp_on_connection()
    {
        var mailbox = Mailbox();
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Status(7, 1, (Hp, 80))));
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Status(7, 1, (Hp, 95))));
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Status(7, 1, (Hp, 40))));

        var update = Assert.Single(Take(mailbox));
        Assert.Equal(40, Attrs(update)[Hp]);
    }

    [Fact]
    public void Cur_hp_only_coalesce_keeps_max_hp_from_older_frame_on_connection()
    {
        var mailbox = Mailbox();
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Status(7, 1, hpIsSkillCost: false, (Hp, 80), (MaxHp, 100))));
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Status(7, 1, (Hp, 95))));

        var update = Assert.Single(Take(mailbox));
        var attrs = Attrs(update);
        Assert.Equal(95, attrs[Hp]);
        Assert.Equal(100, attrs[MaxHp]);
    }

    [Fact]
    public void Max_hp_only_after_cur_hp_on_connection_keeps_both_values()
    {
        var mailbox = Mailbox();
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Status(7, 1, (Hp, 30))));
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Status(7, 1, (MaxHp, 120))));

        var update = Assert.Single(Take(mailbox));
        var attrs = Attrs(update);
        Assert.Equal(30, attrs[Hp]);
        Assert.Equal(120, attrs[MaxHp]);
    }

    [Fact]
    public void Hp_max_pair_sent_together_keeps_newest_pair_on_connection()
    {
        var mailbox = Mailbox();
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Status(7, 1, hpIsSkillCost: false, (Hp, 80), (MaxHp, 100))));
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Status(7, 1, hpIsSkillCost: false, (Hp, 40), (MaxHp, 120))));

        var update = Assert.Single(Take(mailbox));
        var attrs = Attrs(update);
        Assert.Equal(40, attrs[Hp]);
        Assert.Equal(120, attrs[MaxHp]);
    }

    [Fact]
    public void Hp_is_skill_cost_survives_mailbox_encode_round_trip()
    {
        var mailbox = Mailbox();
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Status(42, 3, (Hp, 50), hpIsSkillCost: true)));
        var frame = Assert.Single(Take(mailbox));
        StatusUpdateNetMsg decoded = NetCodec.DecodeStatusUpdate(frame.Payload);
        Assert.True(decoded.HpIsSkillCost);
        byte[] again = NetCodec.EncodeStatusUpdate(decoded);
        Assert.True(NetCodec.DecodeStatusUpdate(again).HpIsSkillCost);
    }

    static OutboundMailbox Mailbox() =>
        new(maxFrames: 4096, maxBytes: 64 * 1024, connectionId: 9, endpoint: "status-merge", hardBytes: 256 * 1024);

    static List<PacketEnvelope> Take(OutboundMailbox mailbox)
    {
        var drained = new List<PacketEnvelope>();
        mailbox.Take(drained);
        return drained;
    }

    static PacketEnvelope Status(ulong entity, uint generation, (int Id, int Value) attribute, bool hpIsSkillCost = false) =>
        Status(entity, generation, hpIsSkillCost, attribute);

    static PacketEnvelope Status(ulong entity, uint generation, bool hpIsSkillCost, params (int Id, int Value)[] attributes) => new()
    {
        Opcode = NetOpcode.StatusUpdate,
        Payload = NetCodec.EncodeStatusUpdate(new StatusUpdateNetMsg
        {
            EntityValue = entity,
            EntityGeneration = generation,
            AttributeIds = attributes.Select(a => a.Id).ToArray(),
            Values = attributes.Select(a => a.Value).ToArray(),
            HpIsSkillCost = hpIsSkillCost
        })
    };

    static PacketEnvelope Move(ulong entity, int destX) => new()
    {
        Opcode = NetOpcode.MoveState,
        Payload = NetCodec.EncodeMoveState(new MoveStateMsg { EntityValue = entity, EntityGeneration = 1, DestX = destX })
    };

    static StatusUpdateNetMsg Decode(PacketEnvelope frame) => NetCodec.DecodeStatusUpdate(frame.Payload);

    static Dictionary<int, int> Attrs(PacketEnvelope frame) =>
        Decode(frame).AttributeIds.Zip(Decode(frame).Values).ToDictionary(p => p.First, p => p.Second);
}