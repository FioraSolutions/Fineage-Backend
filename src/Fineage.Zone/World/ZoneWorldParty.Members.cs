using Fineage.Protocol;
using Fineage.Zone.Party;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    static bool ShouldDisbandParty(int memberCount, bool leaverIsLeader, PartyLeaveKind kind) =>
        memberCount == 2 ||
        (leaverIsLeader && !PartyRules.AllowLeaderLeaveWithoutDisband && kind != PartyLeaveKind.Disconnected);

    string PartyMemberName(int objectId) =>
        _byId.TryGetValue(objectId, out var entity) && entity.Kind == ZoneEntityKind.Player
            ? entity.Name
            : "";

    string? TryPartyLeave(int objectId, PartyLeaveKind kind = PartyLeaveKind.Voluntary, string? leaverNameOverride = null)
    {
        if (_party.Of(objectId) is not { } party)
        {
            _party.Unlink(objectId);
            return "party";
        }

        bool loneMember = party.MemberIds.Count == 1;
        bool wasLeader = party.LeaderObjectId == objectId;
        string leaverName = string.IsNullOrEmpty(leaverNameOverride) ? PartyMemberName(objectId) : leaverNameOverride;
        int membersBefore = party.MemberIds.Count;

        if (ShouldDisbandParty(membersBefore, wasLeader, kind))
        {
            DisbandEntireParty(party);
            return null;
        }

        var remainingOnline = _party.OnlineMatesOf(party, objectId);
        if (kind == PartyLeaveKind.Expelled)
        {
            FanPartyLine(objectId, PartyLines.YouExpelled());
            foreach (int mate in remainingOnline)
                FanPartyLine(mate, PartyLines.MemberExpelled(leaverName));
        }
        else
        {
            FanPartyLine(objectId, PartyLines.YouLeftParty());
            foreach (int mate in remainingOnline)
                FanPartyLine(mate, PartyLines.MemberLeft(leaverName));
        }

        RiftOnPartyLeave(objectId);
        _party.Remove(party, objectId);
        DuelOnPartyRemove(objectId);
        FanPartyList([objectId], 0, 0, []);

        if (party.MemberIds.Count == 0)
        {
            if (loneMember)
                CommandChannelOnPartyEmpty(party);
            return null;
        }

        if (wasLeader && party.MemberIds.Count > 0)
        {
            // aCis Party.java removePartyMember disbands when the leader leaves voluntarily; on disconnect we keep
            // the party and promote the next member so spoil/ground loot (Party.distributeItem) and the membership
            // catalog do not stall. Mobius/Fineage net-protocol: leadership passes to member index 0 (leader-first roster).
            PromotePartyLeader(party, party.MemberIds[0]);
            if (kind == PartyLeaveKind.Disconnected)
                _party.Resync(party);
        }

        if (wasLeader && (PartyRules.AllowLeaderLeaveWithoutDisband || kind == PartyLeaveKind.Disconnected))
            FanPartyLeaderChange(party);

        FanPartyList(party);
        return null;
    }

    void DisbandEntireParty(ZoneParty party)
    {
        int[] ids = party.MemberIds.ToArray();
        var online = ids.Where(id => Online(id) != null).ToArray();
        if (online.Length > 0)
            FanPartyLines(online, PartyLines.PartyDispersed());

        RiftOnPartyDisband(party);
        CommandChannelOnPartyEmpty(party);

        foreach (int id in ids)
        {
            _party.Remove(party, id);
            DuelOnPartyRemove(id);
            FanPartyList([id], 0, 0, []);
        }
    }

    string? TryPartyKick(ZoneSession leader, int targetObjectId)
    {
        if (!IsLive(leader))
            return "world";
        if (_party.Of(leader.ObjectId) is not { } party)
            return "party";
        if (party.LeaderObjectId != leader.ObjectId)
            return "party_leader";
        if (!_party.SameParty(leader.ObjectId, targetObjectId))
            return "target";

        return TryPartyLeave(targetObjectId, PartyLeaveKind.Expelled);
    }

    void FanPartyLeaderChange(ZoneParty party)
    {
        string leaderName = PartyMemberName(party.LeaderObjectId);
        var online = party.MemberIds.Where(id => Online(id) != null).ToArray();
        if (online.Length > 0)
            FanPartyLines(online, PartyLines.NewPartyLeader(leaderName));
    }

    void FanPartyLine(int objectId, SystemMessageMsg line) =>
        NetBridge?.FanoutSystemMessage([objectId], line);

    void FanPartyLines(IReadOnlyList<int> watchers, SystemMessageMsg line) =>
        NetBridge?.FanoutSystemMessage(watchers, line);

    void FanPartyList(ZoneParty party) =>
        FanPartyList(
            party.MemberIds.Where(id => Online(id) != null).ToArray(),
            party.LeaderObjectId,
            party.PartyId,
            BuildPartyRows(party));

    void FanPartyList(IReadOnlyList<int> members, int leaderObjectId, int partyId, PartyMemberEntryMsg[] rows) =>
        NetBridge?.FanoutPartyMemberList(members, new PartyMemberListMsg
        {
            LeaderObjectId = leaderObjectId,
            PartyId = partyId,
            Members = rows
        });

    /// <summary>Mobius <c>Party.changePartyLeader</c>: leader id and roster index 0 stay aligned for BY_TURN loot.</summary>
    void PromotePartyLeader(ZoneParty party, int newLeaderObjectId)
    {
        party.LeaderObjectId = newLeaderObjectId;
        party.MemberIds.Remove(newLeaderObjectId);
        party.MemberIds.Insert(0, newLeaderObjectId);
        _party.NotifyRosterMetadataChanged();
    }

    void FanPartyJoinResult(IReadOnlyList<int> watchers, int response) =>
        NetBridge?.FanoutPartyJoinResult(watchers, new PartyJoinResultMsg { Response = response });

    void FanPartyAsk(IReadOnlyList<int> watchers, PartyAskJoinMsg ask) =>
        NetBridge?.FanoutPartyAskJoin(watchers, ask);

    PartyMemberEntryMsg[] BuildPartyRows(ZoneParty party)
    {
        var members = new PartyMemberEntryMsg[party.MemberIds.Count];
        for (int i = 0; i < party.MemberIds.Count; i++)
        {
            int id = party.MemberIds[i];
            if (!_byId.TryGetValue(id, out var entity))
            {
                members[i] = new PartyMemberEntryMsg { ObjectId = id };
                continue;
            }

            members[i] = new PartyMemberEntryMsg
            {
                ObjectId = entity.ObjectId,
                Name = entity.Name,
                ClassId = entity.ClassId,
                Level = entity.Level,
                CurHp = entity.CurHp,
                MaxHp = entity.MaxHp,
                CurMp = entity.CurMp,
                MaxMp = entity.MaxMp,
                CurCp = entity.MaxCp > 0 ? Math.Clamp(entity.CurCp, 0, entity.MaxCp) : PartyMaxCp(entity),
                MaxCp = entity.MaxCp > 0 ? entity.MaxCp : PartyMaxCp(entity)
            };
        }

        return members;
    }
}