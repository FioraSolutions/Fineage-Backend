using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace Fineage.Net.Contract
{
    public static partial class NetCodec
    {
        public static byte[] EncodeHello(HelloMsg m) => Write(w =>
        {
            w.WriteByte(m.Major);
            w.WriteByte(m.Minor);
            w.WriteString(m.ClientName);
            w.WriteUInt32(m.FeatureFlags);
        });

        public static HelloMsg DecodeHello(ReadOnlySpan<byte> p)
        {
            var r = new Reader(p, "Hello");
            return new HelloMsg
            {
                Major = r.ReadByte(),
                Minor = r.ReadByte(),
                ClientName = r.ReadString(NetCodecLimits.MaxHelloClientNameUtf8Bytes),
                FeatureFlags = r.ReadUInt32()
            };
        }

        public static byte[] EncodeHelloAck(HelloAckMsg m) => Write(w =>
        {
            w.WriteByte(m.Major);
            w.WriteByte(m.Minor);
            w.WriteUInt32(m.FeatureFlags);
            w.WriteString(m.ServerName);
        });

        public static HelloAckMsg DecodeHelloAck(ReadOnlySpan<byte> p)
        {
            var r = new Reader(p);
            return new HelloAckMsg
            {
                Major = r.ReadByte(),
                Minor = r.ReadByte(),
                FeatureFlags = r.ReadUInt32(),
                ServerName = r.ReadString()
            };
        }

        public static byte[] EncodeReject(RejectMsg m) => Write(w =>
        {
            w.WriteString(m.Code);
            w.WriteString(m.Message);
        });

        public static RejectMsg DecodeReject(ReadOnlySpan<byte> p)
        {
            var r = new Reader(p);
            return new RejectMsg { Code = r.ReadString(), Message = r.ReadString() };
        }

        public static byte[] EncodeAuth(AuthMsg m) => Write(w =>
        {
            w.WriteString(m.Account);
            w.WriteString(m.Password);
            w.WriteByte(m.RegisterIfMissing ? (byte)1 : (byte)0);
            // Optional tail. Older peers stop after the register flag and ignore these bytes.
            if (m.Language != null)
                w.WriteString(m.Language);
        });

        public static AuthMsg DecodeAuth(ReadOnlySpan<byte> p)
        {
            var r = new Reader(p, "Auth");
            var msg = new AuthMsg
            {
                Account = r.ReadString(NetCodecLimits.MaxAuthAccountUtf8Bytes),
                Password = r.ReadString(NetCodecLimits.MaxAuthPasswordUtf8Bytes),
                RegisterIfMissing = r.ReadByte() != 0
            };
            if (r.Remaining > 0)
                msg.Language = r.ReadString(NetCodecLimits.MaxAuthAccountUtf8Bytes);
            return msg;
        }

        public static byte[] EncodeAuthResult(AuthResultMsg m) => Write(w =>
        {
            w.WriteByte(m.Ok ? (byte)1 : (byte)0);
            w.WriteString(m.Code);
            w.WriteString(m.Message);
            w.WriteString(m.Account);
        });

        public static AuthResultMsg DecodeAuthResult(ReadOnlySpan<byte> p)
        {
            var r = new Reader(p);
            return new AuthResultMsg
            {
                Ok = r.ReadByte() != 0,
                Code = r.ReadString(),
                Message = r.ReadString(),
                Account = r.ReadString()
            };
        }

        public static byte[] EncodeRestartResponse(RestartResponseMsg m) => Write(w =>
        {
            w.WriteByte((byte)(m.Ok ? 1 : 0));
            w.WriteString(m.Code);
        });

        public static RestartResponseMsg DecodeRestartResponse(ReadOnlySpan<byte> p)
        {
            var r = new Reader(p);
            return new RestartResponseMsg { Ok = r.ReadByte() != 0, Code = r.ReadString() };
        }

        public static byte[] EncodeListCharacters(ListCharactersMsg _) => Array.Empty<byte>();

        public static ListCharactersMsg DecodeListCharacters(ReadOnlySpan<byte> _) => new();

        public static byte[] EncodeListServers(ListServersMsg _) => Array.Empty<byte>();

        public static ListServersMsg DecodeListServers(ReadOnlySpan<byte> _) => new();

        public static byte[] EncodeServerList(ServerListMsg m) => Write(w =>
        {
            w.WriteInt32(m.LastServerId);
            w.WriteUInt16((ushort)m.Servers.Length);
            foreach (GameServerEntryNet row in m.Servers)
                WriteGameServerEntry(w, row);
        });

        public static ServerListMsg DecodeServerList(ReadOnlySpan<byte> p)
        {
            var r = new Reader(p, "ServerList");
            int lastServerId = r.ReadInt32();
            int n = r.ReadUInt16CollectionCount(NetCodecLimits.MaxServerListEntries, "servers");
            var rows = new GameServerEntryNet[n];
            for (int i = 0; i < n; i++)
                rows[i] = ReadGameServerEntry(ref r);
            return new ServerListMsg { LastServerId = lastServerId, Servers = rows };
        }

        public static byte[] EncodeSelectServer(SelectServerMsg m) => Write(w => w.WriteInt32(m.ServerId));

        public static SelectServerMsg DecodeSelectServer(ReadOnlySpan<byte> p)
        {
            var r = new Reader(p, "SelectServer");
            return new SelectServerMsg { ServerId = r.ReadInt32() };
        }

        public static byte[] EncodeSelectServerResult(SelectServerResultMsg m) => Write(w =>
        {
            w.WriteByte(m.Ok ? (byte)1 : (byte)0);
            w.WriteString(m.Code);
            w.WriteString(m.Message);
            w.WriteInt32(m.ServerId);
        });

        public static SelectServerResultMsg DecodeSelectServerResult(ReadOnlySpan<byte> p)
        {
            var r = new Reader(p, "SelectServerResult");
            return new SelectServerResultMsg
            {
                Ok = r.ReadByte() != 0,
                Code = r.ReadString(),
                Message = r.ReadString(),
                ServerId = r.ReadInt32()
            };
        }

        static void WriteGameServerEntry(Writer w, GameServerEntryNet row)
        {
            w.WriteInt32(row.ServerId);
            w.WriteString(row.Name);
            w.WriteString(row.Host);
            w.WriteInt32(row.Port);
            w.WriteString(row.Status);
            w.WriteString(row.Traffic);
            w.WriteString(row.Type);
        }

        static GameServerEntryNet ReadGameServerEntry(ref Reader r) => new()
        {
            ServerId = r.ReadInt32(),
            Name = r.ReadString(NetCodecLimits.MaxGameServerNameUtf8Bytes),
            Host = r.ReadString(NetCodecLimits.MaxGameServerHostUtf8Bytes),
            Port = r.ReadInt32(),
            Status = r.ReadString(NetCodecLimits.MaxServerStatusUtf8Bytes),
            Traffic = r.ReadString(NetCodecLimits.MaxServerTrafficUtf8Bytes),
            Type = r.ReadString(NetCodecLimits.MaxServerTypeUtf8Bytes)
        };

        public static byte[] EncodeCharacterRoster(CharacterRosterMsg m) => Write(w =>
        {
            w.WriteUInt16((ushort)m.Characters.Length);
            foreach (var c in m.Characters)
                WriteSummary(w, c);
            // Backward-compatible weapon enchant tail: older decoders stop after the rows.
            w.WriteUInt16((ushort)m.Characters.Length);
            for (int i = 0; i < m.Characters.Length; i++)
                w.WriteInt32(m.Characters[i].WeaponEnchant);
        });

        public static CharacterRosterMsg DecodeCharacterRoster(ReadOnlySpan<byte> p)
        {
            var r = new Reader(p, "CharacterRoster");
            int n = r.ReadUInt16CollectionCount(NetCodecLimits.MaxCharacterRosterEntries, "characters");
            var rows = new CharacterSummaryNet[n];
            for (int i = 0; i < n; i++)
                rows[i] = ReadSummary(ref r);
            if (r.Remaining >= 2)
            {
                int tail = r.ReadUInt16();
                for (int i = 0; i < tail && i < n && r.Remaining >= 4; i++)
                    rows[i].WeaponEnchant = r.ReadInt32();
            }
            return new CharacterRosterMsg { Characters = rows };
        }

        public static byte[] EncodeCreateCharacter(CreateCharacterMsg m) => Write(w =>
        {
            w.WriteString(m.Name);
            w.WriteInt32(m.ClassId);
            w.WriteInt32(m.Race);
            w.WriteInt32(m.Sex);
            w.WriteInt32(m.HairStyle);
            w.WriteInt32(m.HairColor);
            w.WriteInt32(m.Face);
        });

        public static CreateCharacterMsg DecodeCreateCharacter(ReadOnlySpan<byte> p)
        {
            var r = new Reader(p, "CreateCharacter");
            return new CreateCharacterMsg
            {
                Name = r.ReadString(NetCodecLimits.MaxCharacterNameUtf8Bytes),
                ClassId = r.ReadInt32(),
                Race = r.ReadInt32(),
                Sex = r.ReadInt32(),
                HairStyle = r.ReadInt32(),
                HairColor = r.ReadInt32(),
                Face = r.ReadInt32()
            };
        }

        public static byte[] EncodeCreateResult(CreateResultMsg m) => Write(w =>
        {
            w.WriteByte(m.Ok ? (byte)1 : (byte)0);
            w.WriteString(m.Code);
            w.WriteString(m.Message);
            w.WriteByte(m.Character != null ? (byte)1 : (byte)0);
            if (m.Character != null)
            {
                WriteSummary(w, m.Character);
                w.WriteInt32(m.Character.WeaponEnchant);
            }
        });

        public static CreateResultMsg DecodeCreateResult(ReadOnlySpan<byte> p)
        {
            var r = new Reader(p);
            var msg = new CreateResultMsg
            {
                Ok = r.ReadByte() != 0,
                Code = r.ReadString(),
                Message = r.ReadString()
            };
            if (r.ReadByte() != 0)
            {
                msg.Character = ReadSummary(ref r);
                if (r.Remaining >= 4)
                    msg.Character.WeaponEnchant = r.ReadInt32();
            }
            return msg;
        }

        public static byte[] EncodeSelectCharacter(SelectCharacterMsg m) => Write(w =>
        {
            w.WriteInt32(m.CharacterId);
            w.WriteInt32(m.Slot);
            w.WriteString(m.Name);
        });

        public static SelectCharacterMsg DecodeSelectCharacter(ReadOnlySpan<byte> p)
        {
            var r = new Reader(p);
            return new SelectCharacterMsg
            {
                CharacterId = r.ReadInt32(),
                Slot = r.ReadInt32(),
                Name = r.ReadString()
            };
        }

        public static byte[] EncodeDeleteCharacter(DeleteCharacterMsg m) => Write(w =>
        {
            w.WriteInt32(m.Slot);
            w.WriteInt32(m.CharacterId);
        });

        public static DeleteCharacterMsg DecodeDeleteCharacter(ReadOnlySpan<byte> p)
        {
            var r = new Reader(p);
            return new DeleteCharacterMsg { Slot = r.ReadInt32(), CharacterId = r.ReadInt32() };
        }

        public static byte[] EncodeRestoreCharacter(RestoreCharacterMsg m) => Write(w =>
        {
            w.WriteInt32(m.Slot);
            w.WriteInt32(m.CharacterId);
        });

        public static RestoreCharacterMsg DecodeRestoreCharacter(ReadOnlySpan<byte> p)
        {
            var r = new Reader(p);
            return new RestoreCharacterMsg { Slot = r.ReadInt32(), CharacterId = r.ReadInt32() };
        }

        public static byte[] EncodeDeleteResult(DeleteResultMsg m) => Write(w =>
        {
            w.WriteByte(m.Ok ? (byte)1 : (byte)0);
            w.WriteString(m.Code);
            w.WriteString(m.Message);
            w.WriteInt32(m.Slot);
            w.WriteInt32(m.CharacterId);
        });

        public static DeleteResultMsg DecodeDeleteResult(ReadOnlySpan<byte> p)
        {
            var r = new Reader(p);
            return new DeleteResultMsg
            {
                Ok = r.ReadByte() != 0,
                Code = r.ReadString(),
                Message = r.ReadString(),
                Slot = r.ReadInt32(),
                CharacterId = r.ReadInt32()
            };
        }

        public static byte[] EncodeHandoff(HandoffMsg m) => Write(w =>
        {
            w.WriteString(m.Account);
            w.WriteInt32(m.CharacterId);
            w.WriteString(m.CharacterName);
            w.WriteInt32(m.ClassId);
            w.WriteInt32(m.Race);
            w.WriteInt32(m.Sex);
            w.WriteString(m.Token);
            w.WriteInt64(m.ExpiresUnixSeconds);
            w.WriteString(m.ZoneHost);
            w.WriteInt32(m.ZonePort);
        });

        public static HandoffMsg DecodeHandoff(ReadOnlySpan<byte> p)
        {
            var r = new Reader(p);
            return new HandoffMsg
            {
                Account = r.ReadString(),
                CharacterId = r.ReadInt32(),
                CharacterName = r.ReadString(),
                ClassId = r.ReadInt32(),
                Race = r.ReadInt32(),
                Sex = r.ReadInt32(),
                Token = r.ReadString(),
                ExpiresUnixSeconds = r.ReadInt64(),
                ZoneHost = r.ReadString(),
                ZonePort = r.ReadInt32()
            };
        }

        public static byte[] EncodeZoneAuth(ZoneAuthMsg m) => Write(w =>
        {
            w.WriteString(m.Account);
            w.WriteString(m.Token);
        });

        public static ZoneAuthMsg DecodeZoneAuth(ReadOnlySpan<byte> p)
        {
            var r = new Reader(p, "ZoneAuth");
            return new ZoneAuthMsg
            {
                Account = r.ReadString(NetCodecLimits.MaxAuthAccountUtf8Bytes),
                Token = r.ReadString(NetCodecLimits.MaxHandoffTokenUtf8Bytes)
            };
        }

        public static byte[] EncodeZoneAuthResult(ZoneAuthResultMsg m) => Write(w =>
        {
            w.WriteByte(m.Ok ? (byte)1 : (byte)0);
            w.WriteString(m.Code);
            w.WriteString(m.Message);
            w.WriteUInt64(m.EntityValue);
            w.WriteUInt32(m.EntityGeneration);
        });

        public static ZoneAuthResultMsg DecodeZoneAuthResult(ReadOnlySpan<byte> p)
        {
            var r = new Reader(p);
            return new ZoneAuthResultMsg
            {
                Ok = r.ReadByte() != 0,
                Code = r.ReadString(),
                Message = r.ReadString(),
                EntityValue = r.ReadUInt64(),
                EntityGeneration = r.ReadUInt32()
            };
        }

        public static byte[] EncodeEnterWorld(EnterWorldMsg m)
        {
            if (m.Language == null)
                return Array.Empty<byte>();
            return Write(w => w.WriteString(m.Language));
        }

        public static EnterWorldMsg DecodeEnterWorld(ReadOnlySpan<byte> p)
        {
            if (p.Length == 0)
                return new EnterWorldMsg();
            var r = new Reader(p);
            return new EnterWorldMsg { Language = r.ReadString() };
        }

        public static byte[] EncodePing(PingMsg m) => Write(w =>
        {
            w.WriteUInt32(m.Nonce);
            w.WriteInt64(m.ClientTimestamp);
        });

        public static PingMsg DecodePing(ReadOnlySpan<byte> p)
        {
            var r = new Reader(p, "Ping");
            return new PingMsg { Nonce = r.ReadUInt32(), ClientTimestamp = r.ReadInt64() };
        }

        public static byte[] EncodePong(PongMsg m) => Write(w =>
        {
            w.WriteUInt32(m.Nonce);
            w.WriteInt64(m.ClientTimestamp);
        });

        public static PongMsg DecodePong(ReadOnlySpan<byte> p)
        {
            var r = new Reader(p, "Pong");
            return new PongMsg { Nonce = r.ReadUInt32(), ClientTimestamp = r.ReadInt64() };
        }
    }
}
