using Fineage.Net.Contract;

namespace Fineage.Net.Host;

/// <summary>
/// Combat visuals carry actor/target poses; they must not overtake a coalesced <see cref="NetOpcode.MoveState"/>
/// still sitting in the mailbox open set. Sealing is per participating entity only (#1426 BE-5).
/// </summary>
static class OutboundMoveStateBarriers
{
    public static bool RequiresMoveStateBarrier(ushort opcode) => opcode switch
    {
        NetOpcode.AttackState or NetOpcode.MagicSkillUse or NetOpcode.MagicSkillLaunched
            or NetOpcode.MagicSkillCanceled or NetOpcode.AutoAttackStart or NetOpcode.AutoAttackStop => true,
        _ => false
    };

    public static bool OpenMoveStateParticipates(ushort opcode, ReadOnlySpan<byte> payload, ulong entityValue, uint entityGeneration) =>
        opcode switch
        {
            NetOpcode.AttackState => ParticipatesAttack(payload, entityValue, entityGeneration),
            NetOpcode.MagicSkillUse => ParticipatesMagicSkillUse(payload, entityValue, entityGeneration),
            NetOpcode.MagicSkillLaunched => ParticipatesMagicSkillLaunched(payload, entityValue, entityGeneration),
            NetOpcode.MagicSkillCanceled => ParticipatesObjectId(payload, entityValue, entityGeneration),
            NetOpcode.AutoAttackStart or NetOpcode.AutoAttackStop => ParticipatesAttackStance(payload, entityValue, entityGeneration),
            _ => false
        };

    static bool ParticipatesAttack(ReadOnlySpan<byte> payload, ulong entityValue, uint entityGeneration)
    {
        AttackStateMsg atk = NetCodec.DecodeAttackState(payload);
        if (Matches(entityValue, entityGeneration, atk.AttackerValue, atk.AttackerGeneration))
            return true;
        return atk.TargetValue != 0 && Matches(entityValue, entityGeneration, atk.TargetValue, atk.TargetGeneration);
    }

    static bool ParticipatesMagicSkillUse(ReadOnlySpan<byte> payload, ulong entityValue, uint entityGeneration)
    {
        MagicSkillUseNetMsg cast = NetCodec.DecodeMagicSkillUse(payload);
        if (ParticipatesObjectId(cast.CasterObjectId, entityValue, entityGeneration))
            return true;
        return cast.TargetObjectId != 0 && ParticipatesObjectId(cast.TargetObjectId, entityValue, entityGeneration);
    }

    static bool ParticipatesMagicSkillLaunched(ReadOnlySpan<byte> payload, ulong entityValue, uint entityGeneration)
    {
        MagicSkillLaunchedNetMsg launched = NetCodec.DecodeMagicSkillLaunched(payload);
        if (ParticipatesObjectId(launched.CasterObjectId, entityValue, entityGeneration))
            return true;
        foreach (int targetId in launched.TargetObjectIds ?? Array.Empty<int>())
        {
            if (ParticipatesObjectId(targetId, entityValue, entityGeneration))
                return true;
        }

        foreach (SkillHitNet hit in launched.Hits ?? Array.Empty<SkillHitNet>())
        {
            if (ParticipatesObjectId(hit.TargetObjectId, entityValue, entityGeneration))
                return true;
        }

        return false;
    }

    static bool ParticipatesAttackStance(ReadOnlySpan<byte> payload, ulong entityValue, uint entityGeneration)
    {
        AttackStanceNetMsg stance = NetCodec.DecodeAttackStance(payload);
        return Matches(entityValue, entityGeneration, stance.EntityValue, stance.EntityGeneration);
    }

    static bool ParticipatesObjectId(ReadOnlySpan<byte> payload, ulong entityValue, uint entityGeneration) =>
        ParticipatesObjectId(NetCodec.DecodeMagicSkillCanceled(payload).ObjectId, entityValue, entityGeneration);

    static bool ParticipatesObjectId(int objectId, ulong entityValue, uint entityGeneration) =>
        objectId > 0 && Matches(entityValue, entityGeneration, (ulong)(uint)objectId, generation: null);

    static bool Matches(ulong entityValue, uint entityGeneration, ulong participantValue, uint participantGeneration) =>
        entityValue == participantValue && entityGeneration == participantGeneration;

    static bool Matches(ulong entityValue, uint entityGeneration, ulong participantValue, uint? generation) =>
        entityValue == participantValue && (!generation.HasValue || entityGeneration == generation.Value);
}