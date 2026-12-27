using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Net;
using Fineage.Zone.Party;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>Mobius CT0 Interlude party lifecycle system messages (issue #1496).</summary>
public sealed class PartySystemMessageTests
{
    static (NetTestKit Kit, NetBridgeRecorder Rec) World()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        return (kit, rec);
    }

    static List<SystemMessageMsg> LinesTo(NetBridgeRecorder rec, int objectId) =>
        rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage))
            .Where(call => ((IReadOnlyList<int>)call[0]).Contains(objectId))
            .Select(call => (SystemMessageMsg)call[1]!)
            .ToList();

    static void AssertNoDollarS1(SystemMessageMsg line)
    {
        Assert.DoesNotContain("$s1", line.Text, StringComparison.Ordinal);
        if (line.Params.Length > 0)
            Assert.Contains(line.Params[0], line.Text, StringComparison.Ordinal);
    }

    static async Task<(ZoneSession Leader, ZoneEntity LeaderEntity, ZoneSession Member, ZoneEntity MemberEntity)> JoinedPair(
        NetTestKit kit)
    {
        var (leader, leaderEntity) = await kit.EnterAsync();
        var (member, memberEntity) = await kit.EnterAsync();
        Assert.Null(await kit.World.TryPartyInviteAsync(leader, memberEntity.ObjectId, 0, default));
        Assert.Null(await kit.World.TryPartyAnswerAsync(member, leader.ObjectId, 1, default));
        return (leader, leaderEntity, member, memberEntity);
    }

    static async Task<(ZoneSession Leader, ZoneEntity LeaderEntity, ZoneSession B, ZoneEntity Be, ZoneSession C, ZoneEntity Ce)>
        JoinedTrio(NetTestKit kit)
    {
        var (leader, leaderEntity, member, memberEntity) = await JoinedPair(kit);
        var (third, thirdEntity) = await kit.EnterAsync();
        Assert.Null(await kit.World.TryPartyInviteAsync(leader, thirdEntity.ObjectId, 0, default));
        Assert.Null(await kit.World.TryPartyAnswerAsync(third, leader.ObjectId, 1, default));
        return (leader, leaderEntity, member, memberEntity, third, thirdEntity);
    }

    [Fact]
    public async Task Accepting_an_invite_sends_106_and_107_with_resolved_names()
    {
        var (kit, rec) = World();
        var (leader, leaderEntity, member, memberEntity) = await JoinedPair(kit);

        var joinerLine = Assert.Single(LinesTo(rec, memberEntity.ObjectId), m => m.Id == PartyProtocol.SysMsgYouJoinedParty);
        AssertNoDollarS1(joinerLine);
        Assert.Contains(leaderEntity.Name, joinerLine.Text, StringComparison.Ordinal);

        var partyLine = Assert.Single(LinesTo(rec, leaderEntity.ObjectId), m => m.Id == PartyProtocol.SysMsgMemberJoined);
        AssertNoDollarS1(partyLine);
        Assert.Contains(memberEntity.Name, partyLine.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_two_member_party_disbands_with_only_203_when_someone_leaves()
    {
        var (kit, rec) = World();
        var (leader, leaderEntity, member, memberEntity) = await JoinedPair(kit);
        rec.Calls.Clear();

        Assert.Null(await kit.World.TryPartyLeaveAsync(member, default));

        Assert.Equal(1, LinesTo(rec, memberEntity.ObjectId).Count(m => m.Id == PartyProtocol.SysMsgPartyDispersed));
        Assert.Equal(1, LinesTo(rec, leaderEntity.ObjectId).Count(m => m.Id == PartyProtocol.SysMsgPartyDispersed));
        Assert.Empty(LinesTo(rec, memberEntity.ObjectId).Where(m => m.Id is PartyProtocol.SysMsgYouLeftParty or PartyProtocol.SysMsgMemberLeft));
        Assert.Empty(LinesTo(rec, leaderEntity.ObjectId).Where(m => m.Id is PartyProtocol.SysMsgYouLeftParty or PartyProtocol.SysMsgMemberLeft));
    }

    [Fact]
    public async Task A_two_member_party_disbands_with_only_203_when_the_leader_kicks()
    {
        var (kit, rec) = World();
        var (leader, leaderEntity, member, memberEntity) = await JoinedPair(kit);
        rec.Calls.Clear();

        Assert.Null(await kit.World.TryPartyKickAsync(leader, member.ObjectId, default));

        Assert.Equal(1, LinesTo(rec, memberEntity.ObjectId).Count(m => m.Id == PartyProtocol.SysMsgPartyDispersed));
        Assert.Equal(1, LinesTo(rec, leaderEntity.ObjectId).Count(m => m.Id == PartyProtocol.SysMsgPartyDispersed));
        Assert.Empty(LinesTo(rec, memberEntity.ObjectId).Where(m => m.Id is PartyProtocol.SysMsgYouExpelled or PartyProtocol.SysMsgMemberExpelled));
    }

    [Fact]
    public async Task A_member_leaving_a_party_of_three_sends_200_and_108_once_each()
    {
        var (kit, rec) = World();
        var (leader, leaderEntity, member, memberEntity, third, thirdEntity) = await JoinedTrio(kit);
        rec.Calls.Clear();

        Assert.Null(await kit.World.TryPartyLeaveAsync(member, default));

        Assert.Equal(1, LinesTo(rec, memberEntity.ObjectId).Count(m => m.Id == PartyProtocol.SysMsgYouLeftParty));
        var leftLeader = Assert.Single(LinesTo(rec, leaderEntity.ObjectId), m => m.Id == PartyProtocol.SysMsgMemberLeft);
        AssertNoDollarS1(leftLeader);
        Assert.Contains(memberEntity.Name, leftLeader.Text, StringComparison.Ordinal);
        var leftThird = Assert.Single(LinesTo(rec, thirdEntity.ObjectId), m => m.Id == PartyProtocol.SysMsgMemberLeft);
        AssertNoDollarS1(leftThird);
        Assert.DoesNotContain(LinesTo(rec, leaderEntity.ObjectId), m => m.Id == PartyProtocol.SysMsgPartyDispersed);
    }

    [Fact]
    public async Task A_kick_in_a_party_of_three_sends_202_and_201_once_each()
    {
        var (kit, rec) = World();
        var (leader, leaderEntity, member, memberEntity, _, thirdEntity) = await JoinedTrio(kit);
        rec.Calls.Clear();

        Assert.Null(await kit.World.TryPartyKickAsync(leader, member.ObjectId, default));

        Assert.Equal(1, LinesTo(rec, memberEntity.ObjectId).Count(m => m.Id == PartyProtocol.SysMsgYouExpelled));
        var expelledLeader = Assert.Single(LinesTo(rec, leaderEntity.ObjectId), m => m.Id == PartyProtocol.SysMsgMemberExpelled);
        AssertNoDollarS1(expelledLeader);
        Assert.Equal(1, LinesTo(rec, thirdEntity.ObjectId).Count(m => m.Id == PartyProtocol.SysMsgMemberExpelled));
    }

    [Fact]
    public async Task When_the_leader_leaves_a_party_of_three_everyone_gets_203_only()
    {
        var (kit, rec) = World();
        var (leader, leaderEntity, member, memberEntity, third, thirdEntity) = await JoinedTrio(kit);
        rec.Calls.Clear();

        Assert.Null(await kit.World.TryPartyLeaveAsync(leader, default));

        Assert.Equal(1, LinesTo(rec, leaderEntity.ObjectId).Count(m => m.Id == PartyProtocol.SysMsgPartyDispersed));
        Assert.Equal(1, LinesTo(rec, memberEntity.ObjectId).Count(m => m.Id == PartyProtocol.SysMsgPartyDispersed));
        Assert.Equal(1, LinesTo(rec, thirdEntity.ObjectId).Count(m => m.Id == PartyProtocol.SysMsgPartyDispersed));
        Assert.DoesNotContain(LinesTo(rec, memberEntity.ObjectId), m => m.Id is PartyProtocol.SysMsgMemberLeft or PartyProtocol.SysMsgNewPartyLeader);
    }

    [Fact]
    public async Task When_the_leader_disconnects_from_a_party_of_three_mates_get_108_and_1384_not_203()
    {
        var (kit, rec) = World();
        var (leader, leaderEntity, member, memberEntity, third, thirdEntity) = await JoinedTrio(kit);
        string newLeaderName = memberEntity.Name;
        rec.Calls.Clear();

        await kit.World.LeaveAsync(leader, default);

        var memberLeftForMember = Assert.Single(LinesTo(rec, memberEntity.ObjectId), m => m.Id == PartyProtocol.SysMsgMemberLeft);
        AssertNoDollarS1(memberLeftForMember);
        Assert.Contains(leaderEntity.Name, memberLeftForMember.Text, StringComparison.Ordinal);
        var memberLeftForThird = Assert.Single(LinesTo(rec, thirdEntity.ObjectId), m => m.Id == PartyProtocol.SysMsgMemberLeft);
        Assert.Contains(leaderEntity.Name, memberLeftForThird.Text, StringComparison.Ordinal);

        Assert.Equal(1, LinesTo(rec, memberEntity.ObjectId).Count(m => m.Id == PartyProtocol.SysMsgNewPartyLeader));
        Assert.Equal(1, LinesTo(rec, thirdEntity.ObjectId).Count(m => m.Id == PartyProtocol.SysMsgNewPartyLeader));
        var promoMember = Assert.Single(LinesTo(rec, memberEntity.ObjectId), m => m.Id == PartyProtocol.SysMsgNewPartyLeader);
        AssertNoDollarS1(promoMember);
        Assert.Contains(newLeaderName, promoMember.Text, StringComparison.Ordinal);

        Assert.DoesNotContain(LinesTo(rec, memberEntity.ObjectId), m => m.Id == PartyProtocol.SysMsgPartyDispersed);
        Assert.DoesNotContain(LinesTo(rec, thirdEntity.ObjectId), m => m.Id == PartyProtocol.SysMsgPartyDispersed);
    }

    [Fact]
    public async Task Disconnecting_from_a_party_of_three_notifies_mates_with_108_and_the_real_name()
    {
        var (kit, rec) = World();
        var (leader, leaderEntity, member, memberEntity, _, thirdEntity) = await JoinedTrio(kit);
        rec.Calls.Clear();

        await kit.World.LeaveAsync(member, default);

        var leaderLine = Assert.Single(LinesTo(rec, leaderEntity.ObjectId), m => m.Id == PartyProtocol.SysMsgMemberLeft);
        AssertNoDollarS1(leaderLine);
        Assert.Contains(memberEntity.Name, leaderLine.Text, StringComparison.Ordinal);
        Assert.Equal(1, LinesTo(rec, thirdEntity.ObjectId).Count(m => m.Id == PartyProtocol.SysMsgMemberLeft));
    }

    [Fact]
    public async Task Accepting_when_the_party_is_full_sends_155_twice_and_no_join_result_zero()
    {
        var (kit, rec) = World();
        var (leader, leaderEntity) = await kit.EnterAsync();
        for (int i = 0; i < PartyRules.MaxMembers - 2; i++)
        {
            var (s, e) = await kit.EnterAsync();
            Assert.Null(await kit.World.TryPartyInviteAsync(leader, e.ObjectId, 0, default));
            Assert.Null(await kit.World.TryPartyAnswerAsync(s, leader.ObjectId, 1, default));
        }

        var (invitee, inviteeEntity) = await kit.EnterAsync();
        Assert.Null(await kit.World.TryPartyInviteAsync(leader, inviteeEntity.ObjectId, 0, default));

        var (filler, fillerEntity) = await kit.EnterAsync();
        kit.World.JoinPartyMemberForTests(leaderEntity.ObjectId, fillerEntity.ObjectId);

        rec.Calls.Clear();
        Assert.Null(await kit.World.TryPartyAnswerAsync(invitee, leader.ObjectId, 1, default));

        Assert.Equal(1, LinesTo(rec, leaderEntity.ObjectId).Count(m => m.Id == PartyProtocol.SysMsgPartyFull));
        Assert.Equal(1, LinesTo(rec, inviteeEntity.ObjectId).Count(m => m.Id == PartyProtocol.SysMsgPartyFull));
        var joinResults = rec.Of(nameof(IWorldEventPublisher.FanoutPartyJoinResult))
            .Select(c => (PartyJoinResultMsg)c[1]!)
            .ToList();
        Assert.Single(joinResults);
        Assert.Equal(1, joinResults[0].Response);
    }

    [Fact]
    public async Task A_declined_invite_sends_only_join_result_zero()
    {
        var (kit, rec) = World();
        var (leader, leaderEntity) = await kit.EnterAsync();
        var (member, memberEntity) = await kit.EnterAsync();
        Assert.Null(await kit.World.TryPartyInviteAsync(leader, memberEntity.ObjectId, 0, default));
        rec.Calls.Clear();

        Assert.Null(await kit.World.TryPartyAnswerAsync(member, leader.ObjectId, 0, default));

        Assert.Equal(0, Assert.IsType<PartyJoinResultMsg>(
            Assert.Single(rec.Of(nameof(IWorldEventPublisher.FanoutPartyJoinResult)))[1]).Response);
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage)));
        _ = leaderEntity;
    }

    [Fact]
    public async Task Inviting_into_a_full_party_sends_155_without_a_duplicate_busy_line()
    {
        var (kit, rec) = World();
        var (leader, leaderEntity) = await kit.EnterAsync();
        for (int i = 0; i < PartyRules.MaxMembers - 1; i++)
        {
            var (s, e) = await kit.EnterAsync();
            Assert.Null(await kit.World.TryPartyInviteAsync(leader, e.ObjectId, 0, default));
            Assert.Null(await kit.World.TryPartyAnswerAsync(s, leader.ObjectId, 1, default));
        }

        var (extra, extraEntity) = await kit.EnterAsync();
        rec.Calls.Clear();
        Assert.Equal("party_full", await kit.World.TryPartyInviteAsync(leader, extraEntity.ObjectId, 0, default));
        Assert.Equal(1, LinesTo(rec, leaderEntity.ObjectId).Count(m => m.Id == PartyProtocol.SysMsgPartyFull));
        _ = extra;
    }

    [Fact]
    public async Task Inviting_someone_already_in_a_party_sends_160_once()
    {
        var (kit, rec) = World();
        var (_, _, member, memberEntity) = await JoinedPair(kit);
        var (outsider, outsiderEntity) = await kit.EnterAsync();
        rec.Calls.Clear();

        Assert.Equal("party_busy", await kit.World.TryPartyInviteAsync(outsider, memberEntity.ObjectId, 0, default));
        var line = Assert.Single(LinesTo(rec, outsiderEntity.ObjectId));
        Assert.Equal(PartyProtocol.SysMsgTargetInAnotherParty, line.Id);
        AssertNoDollarS1(line);
        _ = member;
    }
}