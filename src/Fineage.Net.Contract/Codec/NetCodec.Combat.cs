using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace Fineage.Net.Contract
{
    public static partial class NetCodec
    {
        public static byte[] EncodeSelectTarget(SelectTargetNetMsg m) => Write(w => w.WriteInt32(m.TargetObjectId));
        public static SelectTargetNetMsg DecodeSelectTarget(ReadOnlySpan<byte> p) =>
            new() { TargetObjectId = new Reader(p).ReadInt32() };

        public static byte[] EncodeTargetCancelRequest(TargetCancelRequestNetMsg m) => Write(w =>
        {
            if (m.Unselect)
                w.WriteByte(1);
        });

        public static TargetCancelRequestNetMsg DecodeTargetCancelRequest(ReadOnlySpan<byte> p)
        {
            var r = new Reader(p);
            return r.Remaining > 0 ? new TargetCancelRequestNetMsg { Unselect = r.ReadByte() != 0 } : new TargetCancelRequestNetMsg();
        }

        public static byte[] EncodeAttackRequest(AttackRequestNetMsg m) => Write(w =>
        {
            w.WriteInt32(m.TargetObjectId);
            if (m.Forced.HasValue)
                w.WriteByte(m.Forced.Value ? (byte)1 : (byte)0);
        });
        public static AttackRequestNetMsg DecodeAttackRequest(ReadOnlySpan<byte> p)
        {
            var r = new Reader(p);
            var m = new AttackRequestNetMsg { TargetObjectId = r.ReadInt32() };
            if (r.Remaining > 0)
                m.Forced = r.ReadByte() != 0;
            return m;
        }

        public static byte[] EncodeAttackRefused(AttackRefusedNetMsg m) => Write(w =>
        {
            w.WriteInt32(m.TargetObjectId);
            w.WriteByte(m.Forced);
            w.WriteByte(m.AttackActive);
        });

        public static byte[] EncodeActionFailed() => Array.Empty<byte>();
        public static void DecodeActionFailed(ReadOnlySpan<byte> p)
        {
            if (p.Length > 0)
                throw new FormatException("ActionFailed payload must be empty.");
        }

        public static AttackRefusedNetMsg DecodeAttackRefused(ReadOnlySpan<byte> p)
        {
            var r = new Reader(p);
            return new AttackRefusedNetMsg
            {
                TargetObjectId = r.ReadInt32(),
                Forced = r.ReadByte(),
                AttackActive = r.ReadByte()
            };
        }

        public static byte[] EncodeTargetSelected(TargetSelectedNetMsg m) => Write(w =>
        {
            w.WriteInt32(m.TargetObjectId);
            w.WriteInt32(m.ColorHint);
            // Peer aim (Mobius TargetSelected): selector + pose. Self MyTargetSelected mirror omits the tail.
            if (m.SelectorObjectId != 0)
            {
                w.WriteInt32(m.SelectorObjectId);
                w.WriteInt32(m.X);
                w.WriteInt32(m.Y);
                w.WriteInt32(m.Z);
            }
        });

        public static TargetSelectedNetMsg DecodeTargetSelected(ReadOnlySpan<byte> p)
        {
            var r = new Reader(p);
            var m = new TargetSelectedNetMsg { TargetObjectId = r.ReadInt32(), ColorHint = r.ReadInt32() };
            if (r.Remaining >= 16)
            {
                m.SelectorObjectId = r.ReadInt32();
                m.X = r.ReadInt32();
                m.Y = r.ReadInt32();
                m.Z = r.ReadInt32();
            }
            return m;
        }

        public static byte[] EncodeTargetUnselected(TargetUnselectedNetMsg m) => Write(w =>
        {
            w.WriteInt32(m.TargetObjectId);
            if (m.SelectorObjectId != 0)
                w.WriteInt32(m.SelectorObjectId);
        });

        public static TargetUnselectedNetMsg DecodeTargetUnselected(ReadOnlySpan<byte> p)
        {
            var r = new Reader(p);
            var m = new TargetUnselectedNetMsg { TargetObjectId = r.ReadInt32() };
            if (r.Remaining >= 4)
                m.SelectorObjectId = r.ReadInt32();
            return m;
        }

        public static byte[] EncodeAttackState(AttackStateMsg m) => Write(w =>
        {
            w.WriteUInt64(m.AttackerValue);
            w.WriteUInt32(m.AttackerGeneration);
            w.WriteUInt64(m.TargetValue);
            w.WriteUInt32(m.TargetGeneration);
            w.WriteInt32(m.Damage);
            w.WriteByte(m.Flags);
            w.WriteInt32(m.AttackerX);
            w.WriteInt32(m.AttackerY);
            w.WriteInt32(m.AttackerZ);
            w.WriteInt32(m.TargetX);
            w.WriteInt32(m.TargetY);
            w.WriteInt32(m.TargetZ);
            WriteAttackExtraHits(w, m.ExtraHits);
        });

        static void WriteAttackExtraHits(Writer w, AttackHitNet[]? extraHits)
        {
            var extra = extraHits ?? Array.Empty<AttackHitNet>();
            if (extra.Length == 0)
                return;

            bool extended = UsesExtendedAttackHitTail(extra);
            int count = AttackWire.ClampExtraHitCount(extra.Length, extended);
            if (count <= 0)
                return;

            if (extended)
            {
                w.WriteInt32(-count);
                for (int i = 0; i < count; i++)
                {
                    var hit = extra[i];
                    w.WriteInt32(hit?.TargetObjectId ?? 0);
                    w.WriteInt32(hit?.Damage ?? 0);
                    w.WriteByte(hit?.Flags ?? 0);
                }

                return;
            }

            w.WriteInt32(count);
            for (int i = 0; i < count; i++)
            {
                var hit = extra[i];
                w.WriteInt32(hit?.Damage ?? 0);
                w.WriteByte(hit?.Flags ?? 0);
            }
        }

        static bool UsesExtendedAttackHitTail(ReadOnlySpan<AttackHitNet> extra)
        {
            for (int i = 0; i < extra.Length; i++)
            {
                if (extra[i]?.TargetObjectId is > 0)
                    return true;
            }

            return false;
        }

        public static byte[] EncodeMagicSkillLaunched(MagicSkillLaunchedNetMsg m) => Write(w =>
        {
            w.WriteInt32(m.CasterObjectId);
            w.WriteInt32(m.SkillId);
            w.WriteInt32(m.SkillLevel);
            var targets = m.TargetObjectIds ?? Array.Empty<int>();
            w.WriteInt32(targets.Length);
            foreach (int t in targets)
                w.WriteInt32(t);
            // Damage-skill rows ride as a tail (like the Attack hit list): a non-damage launch stays the old frame.
            var hits = m.Hits ?? Array.Empty<SkillHitNet>();
            if (hits.Length > 0)
            {
                w.WriteInt32(hits.Length);
                foreach (var hit in hits)
                {
                    w.WriteInt32(hit.TargetObjectId);
                    w.WriteInt32(hit.Damage);
                    w.WriteByte(hit.Flags);
                }
            }
        });

        public static MagicSkillLaunchedNetMsg DecodeMagicSkillLaunched(ReadOnlySpan<byte> p)
        {
            var r = new Reader(p);
            var m = new MagicSkillLaunchedNetMsg { CasterObjectId = r.ReadInt32(), SkillId = r.ReadInt32(), SkillLevel = r.ReadInt32() };
            int n = r.ReadInt32();
            if (n < 0 || n > 256)
                throw new InvalidDataException("launched target count");
            var targets = new int[n];
            for (int i = 0; i < n; i++)
                targets[i] = r.ReadInt32();
            m.TargetObjectIds = targets;
            if (r.Remaining < 4)
                return m;
            int h = r.ReadInt32();
            if (h < 0 || h > 256)
                throw new InvalidDataException("launched hit count");
            var hits = new SkillHitNet[h];
            for (int i = 0; i < h; i++)
                hits[i] = new SkillHitNet { TargetObjectId = r.ReadInt32(), Damage = r.ReadInt32(), Flags = r.ReadByte() };
            m.Hits = hits;
            return m;
        }

        public static byte[] EncodeMagicSkillCanceled(MagicSkillCanceledNetMsg m) => Write(w => w.WriteInt32(m.ObjectId));

        public static MagicSkillCanceledNetMsg DecodeMagicSkillCanceled(ReadOnlySpan<byte> p) =>
            new() { ObjectId = new Reader(p).ReadInt32() };

        public static byte[] EncodePlaySound(PlaySoundNetMsg m) => Write(w =>
        {
            w.WriteInt32(m.Type);
            w.WriteString(m.File ?? "");
            w.WriteInt32(m.ObjectId);
            w.WriteInt32(m.X);
            w.WriteInt32(m.Y);
            w.WriteInt32(m.Z);
            w.WriteInt32(m.DelayMs);
        });

        public static PlaySoundNetMsg DecodePlaySound(ReadOnlySpan<byte> p)
        {
            var r = new Reader(p);
            return new PlaySoundNetMsg
            {
                Type = r.ReadInt32(),
                File = r.ReadString(),
                ObjectId = r.ReadInt32(),
                X = r.ReadInt32(),
                Y = r.ReadInt32(),
                Z = r.ReadInt32(),
                DelayMs = r.ReadInt32()
            };
        }

        public static AttackStateMsg DecodeAttackState(ReadOnlySpan<byte> p)
        {
            var r = new Reader(p);
            var m = new AttackStateMsg
            {
                AttackerValue = r.ReadUInt64(),
                AttackerGeneration = r.ReadUInt32(),
                TargetValue = r.ReadUInt64(),
                TargetGeneration = r.ReadUInt32(),
                Damage = r.ReadInt32(),
                Flags = r.ReadByte(),
                AttackerX = r.ReadInt32(),
                AttackerY = r.ReadInt32(),
                AttackerZ = r.ReadInt32(),
                TargetX = r.ReadInt32(),
                TargetY = r.ReadInt32(),
                TargetZ = r.ReadInt32()
            };
            if (r.Remaining >= 4)
            {
                int n = r.ReadInt32();
                if (AttackWire.TryGetExtendedExtraHitCount(n, out int extendedRows))
                {
                    var extra = new AttackHitNet[extendedRows];
                    for (int i = 0; i < extendedRows; i++)
                    {
                        extra[i] = new AttackHitNet
                        {
                            TargetObjectId = r.ReadInt32(),
                            Damage = r.ReadInt32(),
                            Flags = r.ReadByte()
                        };
                    }

                    m.ExtraHits = extra;
                }
                else if (AttackWire.TryGetLegacyPositiveExtraHitCount(n, out int legacyRows))
                {
                    var extra = new AttackHitNet[legacyRows];
                    for (int i = 0; i < legacyRows; i++)
                        extra[i] = new AttackHitNet { Damage = r.ReadInt32(), Flags = r.ReadByte() };
                    m.ExtraHits = extra;
                }
                else
                    throw new InvalidDataException("attack hit count");
            }
            return m;
        }

        public static byte[] EncodeStatusUpdate(StatusUpdateNetMsg m) => Write(w =>
        {
            w.WriteUInt64(m.EntityValue);
            w.WriteUInt32(m.EntityGeneration);
            var ids = m.AttributeIds ?? Array.Empty<int>();
            var vals = m.Values ?? Array.Empty<int>();
            int n = Math.Min(ids.Length, vals.Length);
            w.WriteInt32(n);
            for (int i = 0; i < n; i++)
            {
                w.WriteInt32(ids[i]);
                w.WriteInt32(vals[i]);
            }

            // Optional tail: only the "this HP drop is a skill cost" flag needs a byte. Absent = false.
            if (m.HpIsSkillCost)
                w.WriteByte(1);
        });

        public static StatusUpdateNetMsg DecodeStatusUpdate(ReadOnlySpan<byte> p)
        {
            var r = new Reader(p);
            ulong entity = r.ReadUInt64();
            uint gen = r.ReadUInt32();
            int n = r.ReadInt32();
            if (n < 0)
                n = 0;
            var ids = new int[n];
            var vals = new int[n];
            for (int i = 0; i < n; i++)
            {
                ids[i] = r.ReadInt32();
                vals[i] = r.ReadInt32();
            }

            return new StatusUpdateNetMsg
            {
                EntityValue = entity,
                EntityGeneration = gen,
                AttributeIds = ids,
                Values = vals,
                HpIsSkillCost = r.Remaining >= 1 && r.ReadByte() != 0
            };
        }

        public static byte[] EncodeEntityDie(EntityDieMsg m) => Write(w =>
        {
            w.WriteUInt64(m.EntityValue);
            w.WriteUInt32(m.EntityGeneration);
            w.WriteInt32(m.KillerObjectId);
            if (m.RestartFlags != 0)
                w.WriteByte((byte)m.RestartFlags);
        });

        public static EntityDieMsg DecodeEntityDie(ReadOnlySpan<byte> p)
        {
            var r = new Reader(p);
            var die = new EntityDieMsg
            {
                EntityValue = r.ReadUInt64(),
                EntityGeneration = r.ReadUInt32(),
                KillerObjectId = r.ReadInt32()
            };
            if (r.Remaining >= 1)
                die.RestartFlags = r.ReadByte();
            return die;
        }
    }
}
