using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.World;

namespace Fineage.Zone.Net;

sealed partial class NetWorldEventPublisher
{
    void IWorldEventPublisher.FanoutPartyAskJoin(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.PartyAskJoinMsg ask)
    {
        var payload = NetCodec.EncodePartyAskJoin(new PartyAskJoinNetMsg
        {
            RequestorObjectId = ask.RequestorObjectId,
            RequestorName = ask.RequestorName ?? "",
            ItemDistribution = ask.ItemDistribution
        });
        _presence.TryBroadcast(watcherObjectIds, NetOpcode.PartyAskJoin, payload);
    }

    void IWorldEventPublisher.FanoutPartyJoinResult(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.PartyJoinResultMsg result)
    {
        var payload = NetCodec.EncodePartyJoinResult(new PartyJoinResultNetMsg { Response = result.Response });
        _presence.TryBroadcast(watcherObjectIds, NetOpcode.PartyJoinResult, payload);
    }

    /// <summary>
    /// Mobius <c>PartySmallWindowAll(watcher, party)</c> builds the packet <b>per recipient</b>: it writes
    /// <c>memberCount - 1</c> rows and skips the member it is being sent to. The client's PartyWnd therefore
    /// draws only the other members and never a row for the player themself. Fanning one shared roster let
    /// every watcher see itself, which is the "I appear in my own party window" bug. Every recipient gets its
    /// own body here; the leader id stays absolute (Mobius writes <c>getLeaderObjectId()</c> unfiltered), so a
    /// reader that is the leader still gets the right id even though it has no row of its own.
    /// </summary>
    void IWorldEventPublisher.FanoutPartyMemberList(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.PartyMemberListMsg list)
    {
        if ((list.Members?.Length ?? 0) == 0)
        {
            // PartySmallWindowDeleteAll: one empty body closes every watcher's window.
            var closed = NetCodec.EncodePartyMemberList(new PartyMemberListNetMsg
            {
                LeaderObjectId = list.LeaderObjectId,
                PartyId = list.PartyId,
                Members = []
            });
            _presence.TryBroadcast(watcherObjectIds, NetOpcode.PartyMemberList, closed);
            return;
        }

        for (int w = 0; w < watcherObjectIds.Count; w++)
        {
            int watcher = watcherObjectIds[w];
            var body = ToNetPartyMemberList(list, watcher);
            _presence.TrySend(watcher, NetOpcode.PartyMemberList, NetCodec.EncodePartyMemberList(body));
        }
    }

    /// <summary>
    /// The body one watcher receives: the roster without the watcher's own row. Mirrors
    /// <c>PartySmallWindowAll.write()</c>, which loops the party and skips <c>_exclude</c>.
    /// </summary>
    internal static PartyMemberListNetMsg ToNetPartyMemberList(Fineage.Protocol.PartyMemberListMsg list, int watcherObjectId)
    {
        var src = list.Members ?? [];
        int rows = 0;
        for (int i = 0; i < src.Length; i++)
        {
            if (src[i].ObjectId != watcherObjectId)
                rows++;
        }

        var members = new PartyMemberEntryNet[rows];
        int next = 0;
        for (int i = 0; i < src.Length; i++)
        {
            if (src[i].ObjectId == watcherObjectId)
                continue;
            members[next++] = new PartyMemberEntryNet
            {
                ObjectId = src[i].ObjectId,
                Name = src[i].Name ?? "",
                ClassId = src[i].ClassId,
                Level = src[i].Level,
                CurHp = src[i].CurHp,
                MaxHp = src[i].MaxHp,
                CurMp = src[i].CurMp,
                MaxMp = src[i].MaxMp,
                CurCp = src[i].CurCp,
                MaxCp = src[i].MaxCp
            };
        }

        return new PartyMemberListNetMsg
        {
            LeaderObjectId = list.LeaderObjectId,
            PartyId = list.PartyId,
            Members = members
        };
    }

    void IWorldEventPublisher.FanoutPartyMemberUpdate(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.PartyMemberUpdateMsg u)
    {
        var payload = NetCodec.EncodePartyMemberUpdate(new PartyMemberUpdateNetMsg
        {
            ObjectId = u.ObjectId,
            Level = u.Level,
            ClassId = u.ClassId,
            CurHp = u.CurHp,
            MaxHp = u.MaxHp,
            CurMp = u.CurMp,
            MaxMp = u.MaxMp,
            CurCp = u.CurCp,
            MaxCp = u.MaxCp
        });
        _presence.TryBroadcast(watcherObjectIds, NetOpcode.PartyMemberUpdate, payload);
    }

    void IWorldEventPublisher.FanoutPartySpelled(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.AbnormalStatusUpdateMsg update)
    {
        var effects = update.Effects ?? [];
        var rows = new AbnormalEffectNet[effects.Length];
        for (int i = 0; i < effects.Length; i++)
            rows[i] = new AbnormalEffectNet
            {
                Id = effects[i].Id,
                Value = effects[i].Value,
                DurationSeconds = effects[i].DurationSeconds,
                Slot = effects[i].Slot ?? "",
                Visual = effects[i].Visual ?? ""
            };
        var payload = NetCodec.EncodePartySpelled(new AbnormalStatusUpdateNetMsg { ObjectId = update.ObjectId, Effects = rows });
        _presence.TryBroadcastCritical(watcherObjectIds, NetOpcode.PartySpelled, payload);
    }

    void IWorldEventPublisher.FanoutPartyMemberPosition(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.PartyMemberPositionMsg positions)
    {
        var src = positions.Members ?? [];
        var rows = new PartyMemberPositionEntryNet[src.Length];
        for (int i = 0; i < src.Length; i++)
            rows[i] = new PartyMemberPositionEntryNet { ObjectId = src[i].ObjectId, X = src[i].X, Y = src[i].Y, Z = src[i].Z };
        var payload = NetCodec.EncodePartyMemberPosition(new PartyMemberPositionNetMsg { Members = rows });
        _presence.TryBroadcast(watcherObjectIds, NetOpcode.PartyMemberPosition, payload);
    }
}
