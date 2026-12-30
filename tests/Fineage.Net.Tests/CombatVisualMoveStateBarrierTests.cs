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
        Assert.Equal(new[] { NetOpcode.MoveState, NetOpcode.AttackState, NetOpcode.MoveState }, drained.Select(f => f.Opcode).ToArray());
        Assert.Equal(3, NetCodec.DecodeMoveState(drained[0].Payload).DestX);
        Assert.Equal(1008, NetCodec.DecodeMoveState(drained[2].Payload).DestX);
        Assert.Equal(1, drained.Count(f => f.Opcode == NetOpcode.MoveState && NetCodec.DecodeMoveState(f.Payload).EntityValue == bystander));
    }

    [Fact]
    public void Bystander_move_attack_move_stays_one_coalesced_bystander_frame()
    {
        const ulong bystander = 0xBEEF;
        const int attacker = (int)Attacker;
        const int target = (int)Target;
        var mailbox = Mailbox();
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Move(bystander, destX: 10)));
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Move(Attacker, destX: 20)));
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Attack(attacker, target)));
        for (int i = 30; i <= 35; i++)
            Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Move(bystander, destX: i)));

        var drained = Take(mailbox);
        Assert.Equal(
            new[] { NetOpcode.MoveState, NetOpcode.AttackState, NetOpcode.MoveState },
            drained.Select(f => f.Opcode).ToArray());
        Assert.Equal(20, NetCodec.DecodeMoveState(drained[0].Payload).DestX);
        Assert.Equal(35, NetCodec.DecodeMoveState(drained[2].Payload).DestX);
        Assert.Equal(1, drained.Count(f => f.Opcode == NetOpcode.MoveState && NetCodec.DecodeMoveState(f.Payload).EntityValue == bystander));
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
        Assert.Equal(new[] { NetOpcode.MoveState, NetOpcode.AutoAttackStart, NetOpcode.MoveState }, drained.Select(f => f.Opcode).ToArray());
        Assert.Equal(7, NetCodec.DecodeMoveState(drained[0].Payload).DestX);
        Assert.Equal(99, NetCodec.DecodeMoveState(drained[2].Payload).DestX);
    }

    [Fact]
    public void Dropped_Attack_does_not_seal_open_MoveState()
    {
        const int Soft = 4 * 1024;
        var mailbox = new OutboundMailbox(maxFrames: 64, maxBytes: Soft, connectionId: 6, endpoint: "drop-visual", hardBytes: 16 * 1024);
        ulong entity = Attacker;
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Move(entity, destX: 5)));
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Frame(NetOpcode.SystemMessage, Soft - 32)));
        Assert.Equal(MailboxAdmit.Dropped, mailbox.TryAppend(Attack(entity, Target)));
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Move(entity, destX: 9)));

        var drained = Take(mailbox);
        var moves = drained.Where(f => f.Opcode == NetOpcode.MoveState).ToList();
        var move = Assert.Single(moves);
        Assert.Equal(9, NetCodec.DecodeMoveState(move.Payload).DestX);
        Assert.DoesNotContain(drained, f => f.Opcode == NetOpcode.AttackState);
    }

    [Fact]
    public void AttackState_extra_hits_do_not_add_more_move_participants()
    {
        Assert.True(OutboundMoveStateBarriers.TryParticipants(
            NetOpcode.AttackState,
            NetCodec.EncodeAttackState(new AttackStateMsg
            {
                AttackerValue = 1,
                AttackerGeneration = 1,
                TargetValue = 2,
                TargetGeneration = 1,
                ExtraHits = [new AttackHitNet { Damage = 5, Flags = 0x20 }]
            }),
            out OutboundMoveStateBarriers.MoveStateParticipants participants));
        Assert.Equal(new[] { 1, 2 }, participants.ObjectIds.OrderBy(x => x).ToArray());
    }

    [Fact]
    public void AttackState_dual_extra_hit_with_zero_target_id_does_not_add_barrier_participants()
    {
        AttackHitNet[] extraHits = [new() { TargetObjectId = 0, Damage = 5, Flags = 0x20 }];
        Assert.True(OutboundMoveStateBarriers.TryParticipants(
            NetOpcode.AttackState,
            NetCodec.EncodeAttackState(new AttackStateMsg
            {
                AttackerValue = 1,
                AttackerGeneration = 1,
                TargetValue = 2,
                TargetGeneration = 1,
                ExtraHits = extraHits
            }),
            out OutboundMoveStateBarriers.MoveStateParticipants participants));
        Assert.Equal(new[] { 1, 2 }, participants.ObjectIds.OrderBy(x => x).ToArray());
    }

    [Fact]
    public void AttackState_extended_extra_hits_include_splash_target_in_barrier_participants()
    {
        Assert.True(OutboundMoveStateBarriers.TryParticipants(
            NetOpcode.AttackState,
            NetCodec.EncodeAttackState(new AttackStateMsg
            {
                AttackerValue = 1,
                AttackerGeneration = 1,
                TargetValue = 2,
                TargetGeneration = 1,
                ExtraHits =
                [
                    new AttackHitNet { TargetObjectId = 99, Damage = 5, Flags = 0x20 },
                    new AttackHitNet { TargetObjectId = 100, Damage = 3, Flags = 0 }
                ]
            }),
            out OutboundMoveStateBarriers.MoveStateParticipants participants));
        Assert.Equal(new[] { 1, 2, 99, 100 }, participants.ObjectIds.OrderBy(x => x).ToArray());
    }

    [Fact]
    public void Mass_fight_bystander_moves_stay_coalesced_across_many_attacks()
    {
        const ulong bystander = 0xC0FFEE;
        var mailbox = Mailbox();
        const int attacks = 12;
        for (int a = 0; a < attacks; a++)
        {
            Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Move(bystander, destX: 100 + a)));
            Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(Attack(Attacker, Target)));
        }

        var drained = Take(mailbox);
        int bystanderMoves = drained.Count(f => f.Opcode == NetOpcode.MoveState && NetCodec.DecodeMoveState(f.Payload).EntityValue == bystander);
        int attacksSeen = drained.Count(f => f.Opcode == NetOpcode.AttackState);
        Assert.Equal(attacks, attacksSeen);
        Assert.Equal(1, bystanderMoves);
        var bystanderFrame = drained.Single(f =>
            f.Opcode == NetOpcode.MoveState && NetCodec.DecodeMoveState(f.Payload).EntityValue == bystander);
        Assert.Equal(100 + attacks - 1, NetCodec.DecodeMoveState(bystanderFrame.Payload).DestX);
    }

    [Fact]
    public void Truncated_AttackState_does_not_throw_when_nothing_is_open_to_seal()
    {
        var mailbox = Mailbox();
        Assert.Equal(MailboxAdmit.Accepted, mailbox.TryAppend(new PacketEnvelope
        {
            Opcode = NetOpcode.AttackState,
            Payload = [1, 2, 3, 4]
        }));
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

    static PacketEnvelope Frame(ushort opcode, int payloadBytes) => new()
    {
        Opcode = opcode,
        Payload = new byte[payloadBytes]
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