using Fineage.Net.Contract;
using Fineage.Net.Host;
using Xunit;

namespace Fineage.Net.Tests;

/// <summary>BE-5 (#1426): combat visuals must not overtake coalesced <see cref="NetOpcode.MoveState"/>.</summary>
public sealed class CombatVisualMoveStateBarrierTests
{
    const ulong Attacker = 0xA11;
    const ulong Target = 0x7A9;
    const uint Gen = 1;

    [Fact]
    public void Move_then_AttackState_flushes_both_participants_before_attack()
    {
        var mailbox = Mailbox();
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Move(Attacker, destX: 11)));
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Move(Target, destX: 22)));
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Attack(Attacker, Target)));

        var drained = Take(mailbox);
        Assert.Equal(new[] { NetOpcode.MoveState, NetOpcode.MoveState, NetOpcode.AttackState }, drained.Select(f => f.Opcode).ToArray());
        Assert.Equal(11, NetCodec.DecodeMoveState(drained[0].Payload).DestX);
        Assert.Equal(22, NetCodec.DecodeMoveState(drained[1].Payload).DestX);
    }

    [Fact]
    public void Move_then_MagicSkillUse_flushes_caster_and_target_before_cast()
    {
        var mailbox = Mailbox();
        int caster = (int)Attacker;
        int target = (int)Target;
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Move(Attacker, destX: 40)));
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Move(Target, destX: 50)));
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(MagicSkillUse(caster, target)));

        var drained = Take(mailbox);
        Assert.Equal(new[] { NetOpcode.MoveState, NetOpcode.MoveState, NetOpcode.MagicSkillUse }, drained.Select(f => f.Opcode).ToArray());
        Assert.Equal(40, NetCodec.DecodeMoveState(drained[0].Payload).DestX);
        Assert.Equal(50, NetCodec.DecodeMoveState(drained[1].Payload).DestX);
    }

    [Fact]
    public void Move_then_MagicSkillLaunched_and_Canceled_flush_caster_move()
    {
        var mailbox = Mailbox();
        int caster = (int)Attacker;
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Move(Attacker, destX: 60)));
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(MagicSkillLaunched(caster, (int)Target)));
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Move(Attacker, destX: 61)));
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(MagicSkillCanceled(caster)));

        var drained = Take(mailbox);
        Assert.Equal(
            new[] { NetOpcode.MoveState, NetOpcode.MagicSkillLaunched, NetOpcode.MoveState, NetOpcode.MagicSkillCanceled },
            drained.Select(f => f.Opcode).ToArray());
        Assert.Equal(60, NetCodec.DecodeMoveState(drained[0].Payload).DestX);
        Assert.Equal(61, NetCodec.DecodeMoveState(drained[2].Payload).DestX);
    }

    [Fact]
    public void Move_attack_Move_on_same_entity_does_not_coalesce_across_attack()
    {
        var mailbox = Mailbox();
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Move(Attacker, destX: 10)));
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Attack(Attacker, Target)));
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Move(Attacker, destX: 20)));

        var drained = Take(mailbox);
        Assert.Equal(3, drained.Count);
        Assert.Equal(NetOpcode.MoveState, drained[0].Opcode);
        Assert.Equal(10, NetCodec.DecodeMoveState(drained[0].Payload).DestX);
        Assert.Equal(NetOpcode.AttackState, drained[1].Opcode);
        Assert.Equal(NetOpcode.MoveState, drained[2].Opcode);
        Assert.Equal(20, NetCodec.DecodeMoveState(drained[2].Payload).DestX);
    }

    [Fact]
    public void Unrelated_entity_MoveState_still_coalesces_during_combat_visuals_for_others()
    {
        const ulong bystander = 0xBEEF;
        var mailbox = Mailbox();
        for (int i = 1; i <= 8; i++)
            Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Move(bystander, destX: 1000 + i)));
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Move(Attacker, destX: 3)));
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Attack(Attacker, Target)));

        var drained = Take(mailbox);
        Assert.Equal(new[] { NetOpcode.MoveState, NetOpcode.MoveState, NetOpcode.AttackState }, drained.Select(f => f.Opcode).ToArray());
        Assert.Equal(1008, NetCodec.DecodeMoveState(drained[0].Payload).DestX);
        Assert.Equal(3, NetCodec.DecodeMoveState(drained[1].Payload).DestX);
    }

    [Fact]
    public void Move_then_AutoAttackStart_flushes_participant_move_only()
    {
        const ulong other = 0x200;
        var mailbox = Mailbox();
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Move(other, destX: 99)));
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Move(Attacker, destX: 7)));
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(AutoAttackStart(Attacker)));

        var drained = Take(mailbox);
        Assert.Equal(new[] { NetOpcode.MoveState, NetOpcode.MoveState, NetOpcode.AutoAttackStart }, drained.Select(f => f.Opcode).ToArray());
        Assert.Equal(99, NetCodec.DecodeMoveState(drained[0].Payload).DestX);
        Assert.Equal(7, NetCodec.DecodeMoveState(drained[1].Payload).DestX);
    }

    static OutboundMailbox Mailbox() =>
        new(maxFrames: 4096, maxBytes: 64 * 1024, connectionId: 5, endpoint: "combat-move-barrier", hardBytes: 256 * 1024);

    static List<PacketEnvelope> Take(OutboundMailbox mailbox)
    {
        var drained = new List<PacketEnvelope>();
        mailbox.Take(drained);
        return drained;
    }

    static PacketEnvelope Move(ulong entity, int destX) => new()
    {
        Opcode = NetOpcode.MoveState,
        Payload = NetCodec.EncodeMoveState(new MoveStateMsg { EntityValue = entity, EntityGeneration = Gen, DestX = destX })
    };

    static PacketEnvelope Attack(ulong attacker, ulong target) => new()
    {
        Opcode = NetOpcode.AttackState,
        Payload = NetCodec.EncodeAttackState(new AttackStateMsg
        {
            AttackerValue = attacker,
            AttackerGeneration = Gen,
            TargetValue = target,
            TargetGeneration = Gen,
            Damage = 12
        })
    };

    static PacketEnvelope MagicSkillUse(int casterObjectId, int targetObjectId) => new()
    {
        Opcode = NetOpcode.MagicSkillUse,
        Payload = NetCodec.EncodeMagicSkillUse(new MagicSkillUseNetMsg
        {
            CasterObjectId = casterObjectId,
            TargetObjectId = targetObjectId,
            SkillId = 1,
            SkillLevel = 1,
            HitTimeMs = 1,
            ReuseDelayMs = 1,
            CastTimeMs = 1
        })
    };

    static PacketEnvelope MagicSkillLaunched(int casterObjectId, int targetObjectId) => new()
    {
        Opcode = NetOpcode.MagicSkillLaunched,
        Payload = NetCodec.EncodeMagicSkillLaunched(new MagicSkillLaunchedNetMsg
        {
            CasterObjectId = casterObjectId,
            SkillId = 2,
            SkillLevel = 1,
            TargetObjectIds = [targetObjectId]
        })
    };

    static PacketEnvelope MagicSkillCanceled(int objectId) => new()
    {
        Opcode = NetOpcode.MagicSkillCanceled,
        Payload = NetCodec.EncodeMagicSkillCanceled(new MagicSkillCanceledNetMsg { ObjectId = objectId })
    };

    static PacketEnvelope AutoAttackStart(ulong entity) => new()
    {
        Opcode = NetOpcode.AutoAttackStart,
        Payload = NetCodec.EncodeAttackStance(new AttackStanceNetMsg { EntityValue = entity, EntityGeneration = Gen })
    };
}