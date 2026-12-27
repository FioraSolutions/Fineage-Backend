using Fineage.Protocol;
using Fineage.Zone.Party;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    string? TryPartyLeave(int objectId, bool expelled = false)
    {
        if (_party.Of(objectId) is not { } party)
        {
            _party.Unlink(objectId);
            return "party";
        }

        bool loneMember = party.MemberIds.Count == 1;
        bool wasLeader = party.LeaderObjectId == objectId;
        string leaverName = LiveNameOr(objectId, "");
        var remainingOnline = _party.OnlineMatesOf(party, objectId);
        if (expelled)
        {
            NotifyLine(objectId, PartyProtocol.SysMsgYouExpelled, "You have been expelled from the party.");
            if (remainingOnline.Count > 0)
                NotifyLine(remainingOnline, PartyProtocol.SysMsgMemberExpelled, "$s1 was expelled from the party.", leaverName);
        }
        else
        {
            NotifyLine(objectId, PartyProtocol.SysMsgYouLeftParty, "You have withdrawn from the party.");
            if (remainingOnline.Count > 0)
                NotifyLine(remainingOnline, PartyProtocol.SysMsgMemberLeft, "$s1 has left the party.", leaverName);
        }

        RiftOnPartyLeave(objectId);
        _party.Remove(party, objectId);
        DuelOnPartyRemove(objectId);

        // Mobius Party.leave: the leaver is sent PartySmallWindowDeleteAll plus a PartySmallWindowDelete
        // broadcast, i.e. an empty roster aimed at them. Fanning the shrunk roster below only reaches the
        // remaining members (the leaver is already out of MemberIds), so without this the client kept its
        // party window open and every further Leave press was rejected with "party".
        FanPartyList([objectId], 0, 0, []);

        if (party.MemberIds.Count == 0)
        {
            if (loneMember)
                CommandChannelOnPartyEmpty(party);
            return null;
        }

        if (wasLeader && party.MemberIds.Count > 0)
            party.LeaderObjectId = party.MemberIds[0];

        if (party.MemberIds.Count == 1)
        {
            CommandChannelOnPartyShrunkToOne(party);
            int lastId = party.MemberIds[0];
            NotifyLine([lastId], PartyProtocol.SysMsgPartyDispersed, "The party has dispersed.");
            _party.Remove(party, lastId);
            DuelOnPartyRemove(lastId);
            // Mobius sends an empty list so the last member's window closes.
            FanPartyList([lastId], 0, 0, []);
            return null;
        }

        if (wasLeader && party.MemberIds.Count >= 2)
            NotifyPartyLeaderChange(party);

        FanPartyList(party);
        return null;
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

        return TryPartyLeave(targetObjectId, expelled: true);
    }

    void NotifyPartyLeaderChange(ZoneParty party)
    {
        string leaderName = LiveNameOr(party.LeaderObjectId, "");
        var online = party.MemberIds.Where(id => Online(id) != null).ToArray();
        if (online.Length > 0)
            NotifyLine(online, PartyProtocol.SysMsgNewPartyLeader, "$s1 has become the party leader.", leaderName);
    }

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
