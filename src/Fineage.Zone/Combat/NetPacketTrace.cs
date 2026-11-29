using System.Diagnostics;
using System.Reflection;
using System.Text;
using Fineage.Net.Contract;
using Fineage.Net.Host;

namespace Fineage.Zone.Combat;

/// <summary>
/// <see cref="CombatTrace"/> lines for the packet flow of a session: <c>net.rx</c> for every frame a client sent
/// (logged before it is handled) and <c>net.tx</c> for every frame written to a client socket (at the actual write,
/// after coalescing; <c>queuedMs</c> = time it sat in the mailbox). Combat and movement payloads are decoded into
/// <c>key=value</c> pairs; <c>*Value</c> entity handles are printed as zone object ids.
/// </summary>
public static class NetPacketTrace
{
    static Dictionary<ushort, string>? _names;
    static readonly Dictionary<Type, PropertyInfo[]> Props = new();

    /// <summary>Points <see cref="NetConnection.OutboundTrace"/> at <see cref="Outbound"/> while the trace is on.</summary>
    public static void Install()
    {
        NetConnection.OutboundTrace = CombatTrace.Enabled ? Outbound : null;
    }

    public static void Inbound(int objectId, PacketEnvelope envelope)
    {
        if (!CombatTrace.Enabled)
            return;
        CombatTrace.Write("net.rx",
            ("obj", objectId), ("op", OpName(envelope.Opcode)), ("seq", envelope.RequestSequence),
            ("body", Describe(envelope.Opcode, envelope.Payload)));
    }

    static void Outbound(NetConnection conn, PacketEnvelope envelope)
    {
        if (!CombatTrace.Enabled)
            return;
        long queued = envelope.MailboxQueuedAtTimestamp;
        long queuedMs = queued > 0 ? (long)Stopwatch.GetElapsedTime(queued).TotalMilliseconds : -1;
        CombatTrace.Write("net.tx",
            ("to", conn.BoundObjectId), ("op", OpName(envelope.Opcode)), ("queuedMs", queuedMs),
            ("body", Describe(envelope.Opcode, envelope.Payload)));
    }

    public static string OpName(ushort opcode)
    {
        var names = _names;
        if (names == null)
        {
            names = new Dictionary<ushort, string>();
            AddConsts(names, typeof(NetOpcode));
            AddConsts(names, typeof(NetOpcodeMobius));
            _names = names;
        }
        return names.TryGetValue(opcode, out string? n) ? n : "0x" + opcode.ToString("X4");
    }

    static void AddConsts(Dictionary<ushort, string> names, Type t)
    {
        foreach (FieldInfo f in t.GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            if (f.IsLiteral && f.FieldType == typeof(ushort) && f.GetRawConstantValue() is ushort v)
                names.TryAdd(v, f.Name);
        }
    }

    public static string Describe(ushort opcode, byte[]? payload)
    {
        if (payload == null || payload.Length == 0)
            return "";
        try
        {
            object? body = opcode switch
            {
                NetOpcode.MoveInput => NetCodec.DecodeMoveInput(payload),
                NetOpcode.ValidatePosition => NetCodec.DecodeValidatePosition(payload),
                NetOpcode.RequestActionUse => NetCodec.DecodeActionUse(payload),
                NetOpcode.SelectTarget => NetCodec.DecodeSelectTarget(payload),
                NetOpcode.AttackRequest => NetCodec.DecodeAttackRequest(payload),
                NetOpcode.MoveState => NetCodec.DecodeMoveState(payload),
                NetOpcode.PositionCorrection => NetCodec.DecodePositionCorrection(payload),
                NetOpcode.EntityDespawn => NetCodec.DecodeEntityDespawn(payload),
                NetOpcode.AttackState => NetCodec.DecodeAttackState(payload),
                NetOpcode.StatusUpdate => NetCodec.DecodeStatusUpdate(payload),
                NetOpcode.EntityDie => NetCodec.DecodeEntityDie(payload),
                NetOpcode.TargetSelected => NetCodec.DecodeTargetSelected(payload),
                NetOpcode.AutoAttackStart or NetOpcode.AutoAttackStop => NetCodec.DecodeAttackStance(payload),
                _ => null
            };
            return body == null ? "len=" + payload.Length : Fields(body);
        }
        catch (Exception ex)
        {
            return "len=" + payload.Length + " decodeError=" + ex.GetType().Name;
        }
    }

    static string Fields(object body)
    {
        PropertyInfo[] props;
        lock (Props)
        {
            if (!Props.TryGetValue(body.GetType(), out props!))
            {
                props = body.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)
                    .Where(p => p.GetIndexParameters().Length == 0 && !p.Name.EndsWith("Generation", StringComparison.Ordinal))
                    .ToArray();
                Props[body.GetType()] = props;
            }
        }

        var sb = new StringBuilder(96);
        foreach (PropertyInfo p in props)
        {
            object? v = p.GetValue(body);
            if (v == null)
                continue;
            string name = p.Name;
            string text;
            if (v is ulong handle && name.EndsWith("Value", StringComparison.Ordinal))
            {
                name = name == "EntityValue" ? "id" : name[..^"Value".Length];
                text = unchecked((int)handle).ToString();
            }
            else if (v is int[] ints)
                text = "[" + string.Join(",", ints) + "]";
            else if (v is Array arr)
                text = "n" + arr.Length;
            else if (v is string s)
                text = s.Replace(' ', '_');
            else if (p.PropertyType.IsPrimitive || p.PropertyType.IsEnum)
                text = v.ToString() ?? "";
            else
                continue;
            if (sb.Length > 0)
                sb.Append(' ');
            sb.Append(name).Append('=').Append(text);
        }
        return sb.ToString();
    }
}
