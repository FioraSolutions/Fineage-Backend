using System.IO;
using Fineage.Net.Contract;

namespace Fineage.Net.Host;

/// <summary>
/// Combat visuals carry actor/target poses; they must not overtake a coalesced <see cref="NetOpcode.MoveState"/>
/// still sitting in the mailbox open set or a <c>WorldFanoutBatch</c> replaceable slot (#1426 BE-5).
/// </summary>
static class OutboundMoveStateBarriers
{
    public static bool RequiresMoveStateBarrier(ushort opcode) => opcode switch
    {
        NetOpcode.AttackState or NetOpcode.MagicSkillUse or NetOpcode.MagicSkillLaunched
            or NetOpcode.MagicSkillCanceled or NetOpcode.AutoAttackStart or NetOpcode.AutoAttackStop => true,
        _ => false
    };

    /// <summary>Decode <paramref name="payload"/> once; returns false when the frame is too short to name participants.</summary>
    public static bool TryParticipants(ushort opcode, ReadOnlySpan<byte> payload, out MoveStateParticipants participants)
    {
        try
        {
            participants = BuildParticipants(BuildParticipantList(opcode, payload));
            return true;
        }
        catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or EndOfStreamException)
        {
            NetHostLog.Error(
                $"outbound combat visual opcode={opcode} payloadLength={payload.Length} bytes: cannot decode move-state participants ({ex.Message})");
            participants = default;
            return false;
        }
    }

    static List<(ulong Value, uint Generation, bool ExactGeneration)> BuildParticipantList(ushort opcode, ReadOnlySpan<byte> payload)
    {
        var list = new List<(ulong Value, uint Generation, bool ExactGeneration)>(4);
        switch (opcode)
        {
            case NetOpcode.AttackState:
                AddAttack(list, NetCodec.DecodeAttackState(payload));
                break;
            case NetOpcode.MagicSkillUse:
                AddMagicSkillUse(list, NetCodec.DecodeMagicSkillUse(payload));
                break;
            case NetOpcode.MagicSkillLaunched:
                AddMagicSkillLaunched(list, NetCodec.DecodeMagicSkillLaunched(payload));
                break;
            case NetOpcode.MagicSkillCanceled:
                AddObjectId(list, NetCodec.DecodeMagicSkillCanceled(payload).ObjectId);
                break;
            case NetOpcode.AutoAttackStart or NetOpcode.AutoAttackStop:
                {
                    AttackStanceNetMsg stance = NetCodec.DecodeAttackStance(payload);
                    AddExact(list, stance.EntityValue, stance.EntityGeneration);
                    break;
                }
        }

        return list;
    }

    public readonly struct MoveStateParticipants
    {
        readonly (ulong Value, uint Generation, bool ExactGeneration)[] _entries;

        MoveStateParticipants((ulong Value, uint Generation, bool ExactGeneration)[] entries) => _entries = entries;

        internal static MoveStateParticipants FromList(List<(ulong Value, uint Generation, bool ExactGeneration)> entries) =>
            new(entries.ToArray());

        public bool IsEmpty => _entries.Length == 0;

        public bool ContainsMoveState(ulong entityValue, uint entityGeneration)
        {
            foreach ((ulong value, uint generation, bool exactGeneration) in _entries)
            {
                if (entityValue == value && (!exactGeneration || entityGeneration == generation))
                    return true;
            }

            return false;
        }

        public IEnumerable<int> ObjectIds
        {
            get
            {
                foreach ((ulong value, _, _) in _entries)
                    yield return (int)value;
            }
        }
    }

    static void AddExact(List<(ulong Value, uint Generation, bool ExactGeneration)> list, ulong value, uint generation)
    {
        if (value != 0)
            list.Add((value, generation, true));
    }

    static void AddObjectId(List<(ulong Value, uint Generation, bool ExactGeneration)> list, int objectId)
    {
        if (objectId > 0)
            list.Add(((ulong)(uint)objectId, 0, false));
    }

    static void AddAttack(List<(ulong Value, uint Generation, bool ExactGeneration)> list, AttackStateMsg atk)
    {
        AddExact(list, atk.AttackerValue, atk.AttackerGeneration);
        AddExact(list, atk.TargetValue, atk.TargetGeneration);
        foreach (AttackHitNet? hit in atk.ExtraHits ?? Array.Empty<AttackHitNet>())
        {
            if (hit is { TargetObjectId: > 0 })
                AddObjectId(list, hit.TargetObjectId);
        }
    }

    static void AddMagicSkillUse(List<(ulong Value, uint Generation, bool ExactGeneration)> list, MagicSkillUseNetMsg cast)
    {
        AddObjectId(list, cast.CasterObjectId);
        AddObjectId(list, cast.TargetObjectId);
    }

    static void AddMagicSkillLaunched(List<(ulong Value, uint Generation, bool ExactGeneration)> list, MagicSkillLaunchedNetMsg launched)
    {
        AddObjectId(list, launched.CasterObjectId);
        foreach (int targetId in launched.TargetObjectIds ?? Array.Empty<int>())
            AddObjectId(list, targetId);
        foreach (SkillHitNet hit in launched.Hits ?? Array.Empty<SkillHitNet>())
            AddObjectId(list, hit.TargetObjectId);
    }

    static MoveStateParticipants BuildParticipants(List<(ulong Value, uint Generation, bool ExactGeneration)> list) =>
        MoveStateParticipants.FromList(list);
}