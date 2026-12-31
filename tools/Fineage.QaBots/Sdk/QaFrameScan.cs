using Fineage.LoadTest.Bot;
using Fineage.Net.Contract;

namespace Fineage.QaBots.Sdk;

internal static class QaFrameScan
{
    public static bool TryPartyMemberListMemberCount(FineageBotClient bot, int afterFrame, out int memberCount)
    {
        memberCount = 0;
        int i = 0;
        foreach (var frame in bot.ObservationLog.Snapshot())
        {
            if (++i <= afterFrame)
                continue;
            if (frame.Opcode != NetOpcode.PartyMemberList)
                continue;
            var list = NetCodec.DecodePartyMemberList(frame.Payload);
            memberCount = list.Members?.Length ?? 0;
            return true;
        }

        return false;
    }
}