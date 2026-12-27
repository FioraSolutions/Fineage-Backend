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

    static async Task<(ZoneSession Leader, ZoneEntity LeaderEntity, ZoneSession Member, ZoneEntity MemberEntity)> JoinedPair(
        NetTestKit kit)
    {
        var (leader, leaderEntity) = await kit.EnterAsync();
        var (member, memberEntity) = await kit.EnterAsync();
        Assert.Null(await kit.World.TryPartyInviteAsync(leader, memberEntity.ObjectId, 0, default));
        Assert.Null(await kit.World.TryPartyAnswerAsync(member, leader.ObjectId, 1, default));
        return (leader, leaderEntity, member, memberEntity);
    }

    [Fact]
    public async Task Accepting_an_invite_sends_106_to_the_joiner_and_107_to_existing_members()
    {
        var (kit, rec) = World();
        var (leader, leaderEntity, member, memberEntity) = await JoinedPair(kit);

        Assert.Contains(LinesTo(rec, memberEntity.ObjectId),
            m => m.Id == PartyProtocol.SysMsgYouJoinedParty && m.Params is [var n] && n == leaderEntity.Name);
        Assert.Contains(LinesTo(rec, leaderEntity.ObjectId),
            m => m.Id == PartyProtocol.SysMsgMemberJoined && m.Params is [var n] && n == memberEntity.Name);
    }

    [Fact]
    public async Task Leaving_sends_200_to_the_leaver_and_108_to_party_mates()
    {
        var (kit, rec) = World();
        var (leader, leaderEntity, member, memberEntity) = await JoinedPair(kit);
        rec.Calls.Clear();

        Assert.Null(await kit.World.TryPartyLeaveAsync(member, default));

        Assert.Contains(LinesTo(rec, memberEntity.ObjectId), m => m.Id == PartyProtocol.SysMsgYouLeftParty);
        Assert.Contains(LinesTo(rec, leaderEntity.ObjectId),
            m => m.Id == PartyProtocol.SysMsgMemberLeft && m.Params is [var n] && n == memberEntity.Name);
    }

    [Fact]
    public async Task Kicking_sends_202_to_the_target_and_201_to_remaining_members()
    {
        var (kit, rec) = World();
        var (leader, leaderEntity, member, memberEntity) = await JoinedPair(kit);
        rec.Calls.Clear();

        Assert.Null(await kit.World.TryPartyKickAsync(leader, member.ObjectId, default));

        Assert.Contains(LinesTo(rec, memberEntity.ObjectId), m => m.Id == PartyProtocol.SysMsgYouExpelled);
        Assert.Contains(LinesTo(rec, leaderEntity.ObjectId),
            m => m.Id == PartyProtocol.SysMsgMemberExpelled && m.Params is [var n] && n == memberEntity.Name);
    }

    [Fact]
    public async Task The_last_member_of_a_two_man_party_gets_203_when_it_dissolves()
    {
        var (kit, rec) = World();
        var (leader, leaderEntity, member, memberEntity) = await JoinedPair(kit);
        rec.Calls.Clear();

        Assert.Null(await kit.World.TryPartyLeaveAsync(member, default));

        Assert.Contains(LinesTo(rec, leaderEntity.ObjectId), m => m.Id == PartyProtocol.SysMsgPartyDispersed);
    }

    [Fact]
    public async Task When_the_leader_leaves_a_party_of_three_the_new_leader_gets_1384()
    {
        var (kit, rec) = World();
        var (leader, leaderEntity, member, memberEntity) = await JoinedPair(kit);
        var (third, thirdEntity) = await kit.EnterAsync();
        Assert.Null(await kit.World.TryPartyInviteAsync(leader, thirdEntity.ObjectId, 0, default));
        Assert.Null(await kit.World.TryPartyAnswerAsync(third, leader.ObjectId, 1, default));
        rec.Calls.Clear();

        Assert.Null(await kit.World.TryPartyLeaveAsync(leader, default));

        Assert.Contains(LinesTo(rec, memberEntity.ObjectId),
            m => m.Id == PartyProtocol.SysMsgNewPartyLeader && m.Params is [var n] && n == memberEntity.Name);
        Assert.Contains(LinesTo(rec, thirdEntity.ObjectId),
            m => m.Id == PartyProtocol.SysMsgNewPartyLeader && m.Params is [var n] && n == memberEntity.Name);
        var mateLines = LinesTo(rec, leaderEntity.ObjectId).Where(m => m.Id == PartyProtocol.SysMsgNewPartyLeader).ToList();
        Assert.Empty(mateLines);
    }

    [Fact]
    public async Task An_explicit_leader_change_sends_1384_to_the_party()
    {
        var (kit, rec) = World();
        var (leader, _, member, memberEntity) = await JoinedPair(kit);
        rec.Calls.Clear();

        Assert.Null(await kit.World.TryPartyChangeLeaderAsync(leader, member.ObjectId, default));

        Assert.Contains(LinesTo(rec, memberEntity.ObjectId),
            m => m.Id == PartyProtocol.SysMsgNewPartyLeader && m.Params is [var n] && n == memberEntity.Name);
    }

    [Fact]
    public async Task Inviting_into_a_full_party_sends_155_to_the_inviter()
    {
        var (kit, rec) = World();
        var (leader, leaderEntity) = await kit.EnterAsync();
        var sessions = new List<(ZoneSession S, ZoneEntity E)> { (leader, leaderEntity) };
        for (int i = 0; i < PartyRules.MaxMembers - 1; i++)
        {
            var (s, e) = await kit.EnterAsync();
            Assert.Null(await kit.World.TryPartyInviteAsync(leader, e.ObjectId, 0, default));
            Assert.Null(await kit.World.TryPartyAnswerAsync(s, leader.ObjectId, 1, default));
            sessions.Add((s, e));
        }

        var (extra, extraEntity) = await kit.EnterAsync();
        rec.Calls.Clear();
        Assert.Equal("party_full", await kit.World.TryPartyInviteAsync(leader, extraEntity.ObjectId, 0, default));
        Assert.Contains(LinesTo(rec, leaderEntity.ObjectId), m => m.Id == PartyProtocol.SysMsgPartyFull);
        _ = extra;
    }

    [Fact]
    public async Task Inviting_someone_already_in_a_party_sends_160_to_the_inviter()
    {
        var (kit, rec) = World();
        var (leader, leaderEntity, member, memberEntity) = await JoinedPair(kit);
        var (outsider, outsiderEntity) = await kit.EnterAsync();
        rec.Calls.Clear();

        Assert.Equal("party_busy", await kit.World.TryPartyInviteAsync(outsider, memberEntity.ObjectId, 0, default));
        Assert.Contains(LinesTo(rec, outsiderEntity.ObjectId),
            m => m.Id == PartyProtocol.SysMsgTargetInAnotherParty && m.Params is [var n] && n == memberEntity.Name);
        _ = leader;
    }

    [Fact]
    public async Task A_declined_invite_sends_join_result_zero_without_system_message_305()
    {
        var (kit, rec) = World();
        var (leader, leaderEntity) = await kit.EnterAsync();
        var (member, memberEntity) = await kit.EnterAsync();
        Assert.Null(await kit.World.TryPartyInviteAsync(leader, memberEntity.ObjectId, 0, default));
        rec.Calls.Clear();

        Assert.Null(await kit.World.TryPartyAnswerAsync(member, leader.ObjectId, 0, default));

        Assert.Equal(0, Assert.IsType<PartyJoinResultMsg>(
            Assert.Single(rec.Of(nameof(IWorldEventPublisher.FanoutPartyJoinResult)))[1]).Response);
        Assert.DoesNotContain(rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage)),
            call => ((SystemMessageMsg)call[1]!).Id == 305);
        _ = leaderEntity;
    }
}