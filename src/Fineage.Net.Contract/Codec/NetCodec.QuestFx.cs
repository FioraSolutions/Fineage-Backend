using System;

namespace Fineage.Net.Contract
{
    public static partial class NetCodec
    {
        public static byte[] EncodeCompassZone(CompassZoneNetMsg m) => Write(w => w.WriteInt32(m.ZoneCode));

        public static CompassZoneNetMsg DecodeCompassZone(ReadOnlySpan<byte> p)
        {
            var r = new Reader(p);
            return new CompassZoneNetMsg { ZoneCode = r.ReadInt32() };
        }

        public static byte[] EncodeQuestDirection(QuestDirectionNetMsg m) => Write(w =>
        {
            w.WriteInt32(m.QuestId);
            w.WriteByte(m.Show ? (byte)1 : (byte)0);
            w.WriteInt32(m.X);
            w.WriteInt32(m.Y);
            w.WriteInt32(m.Z);
        });

        public static QuestDirectionNetMsg DecodeQuestDirection(ReadOnlySpan<byte> p)
        {
            var r = new Reader(p);
            return new QuestDirectionNetMsg
            {
                QuestId = r.ReadInt32(),
                Show = r.ReadByte() != 0,
                X = r.ReadInt32(),
                Y = r.ReadInt32(),
                Z = r.ReadInt32()
            };
        }

        public static byte[] EncodeShowQuestMark(ShowQuestMarkNetMsg m) => Write(w => w.WriteInt32(m.QuestId));

        public static ShowQuestMarkNetMsg DecodeShowQuestMark(ReadOnlySpan<byte> p)
        {
            var r = new Reader(p);
            return new ShowQuestMarkNetMsg { QuestId = r.ReadInt32() };
        }

        public static byte[] EncodeTutorialUi(TutorialUiNetMsg m) => Write(w =>
        {
            w.WriteByte((byte)m.Kind);
            w.WriteString(m.Html ?? "");
            w.WriteInt32(m.EventId);
            w.WriteByte(m.On ? (byte)1 : (byte)0);
        });

        public static TutorialUiNetMsg DecodeTutorialUi(ReadOnlySpan<byte> p)
        {
            var r = new Reader(p);
            return new TutorialUiNetMsg
            {
                Kind = (TutorialUiKind)r.ReadByte(),
                Html = r.ReadString(),
                EventId = r.ReadInt32(),
                On = r.ReadByte() != 0
            };
        }

        public static byte[] EncodeRequestTutorialText(RequestTutorialTextNetMsg m) => Write(w => w.WriteString(m.Text ?? ""));

        public static RequestTutorialTextNetMsg DecodeRequestTutorialText(ReadOnlySpan<byte> p)
        {
            var r = new Reader(p);
            return new RequestTutorialTextNetMsg { Text = r.ReadString() };
        }

        public static byte[] EncodeRequestTutorialNumber(RequestTutorialNumberNetMsg m) => Write(w => w.WriteInt32(m.Number));

        public static RequestTutorialNumberNetMsg DecodeRequestTutorialNumber(ReadOnlySpan<byte> p)
        {
            var r = new Reader(p);
            return new RequestTutorialNumberNetMsg { Number = r.ReadInt32() };
        }
    }
}
