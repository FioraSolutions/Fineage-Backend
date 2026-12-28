using Fineage.Protocol;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>Command channel (MPCC): invite second party, oust, leave.</summary>
public sealed class NetCommandChannelTests
{
    static (NetTestKit Kit, NetBridgeRecorder Rec) World()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        return (kit, rec);
    }

    static async Task<(ZoneSession Leader, ZoneEntity LeaderEntity, ZoneSession Member, ZoneEntity MemberEntity)> PartyOfTwo(NetTestKit kit)
    {
        var (leader, leaderEntity) = await kit.EnterAsync(level: 40);
        var (member, memberEntity) = await kit.EnterAsync(level: 20);
        Assert.Null(await kit.World.TryPartyInviteAsync(leader, memberEntity.ObjectId, 0, default));
        Assert.Null(await kit.World.TryPartyAnswerAsync(member, leaderEntity.ObjectId, 1, default));
        return (leader, leaderEntity, member, memberEntity);
    }

    static async Task ClanLeaderLevel5(NetTestKit kit, ZoneSession leader, ZoneEntity leaderEntity)
    {
        Assert.Null(await kit.World.TryClanCreateAsync(leader, new ClanCreateRequestMsg { Name = "MpccClan" + leader.ObjectId }, kit.Now, default));
        Assert.True(kit.World.SetClanLevel(leaderEntity.ClanId, CommandChannelProtocol.MinClanLevel));
    }

    static HashSet<int> CommandChannelCloseRecipients(NetBridgeRecorder rec) =>
        rec.Of(nameof(IWorldEventPublisher.FanoutCommandChannelClose))
            .SelectMany(call => (IReadOnlyList<int>)call[0])
            .ToHashSet();

    static void AssertAllFourReceivedCommandChannelClose(
        NetBridgeRecorder rec,
        ZoneEntity inviterLeader,
        ZoneEntity inviterMember,
        ZoneEntity acceptorLeader,
        ZoneEntity acceptorMember)
    {
        var recipients = CommandChannelCloseRecipients(rec);
        Assert.Equal(4, recipients.Count);
        Assert.Contains(inviterLeader.ObjectId, recipients);
        Assert.Contains(inviterMember.ObjectId, recipients);
        Assert.Contains(acceptorLeader.ObjectId, recipients);
        Assert.Contains(acceptorMember.ObjectId, recipients);
    }

    [Fact]
    public async Task Formation_gate_requires_clan_leader_level5_or_alternate_paths()
    {
        var (kit, _) = World();
        var (inviter, inviterEntity, _, _) = await PartyOfTwo(kit);
        var (_, _, _, otherEntity) = await PartyOfTwo(kit);

        Assert.Equal("command_channel_formation", await kit.World.TryCommandChannelAskAsync(inviter, otherEntity.Name, default));

        await ClanLeaderLevel5(kit, inviter, inviterEntity);
        Assert.Null(await kit.World.TryCommandChannelAskAsync(inviter, otherEntity.Name, default));
    }

    [Fact]
    public async Task Accept_creates_channel_and_fanouts_open_and_info()
    {
        var (kit, rec) = World();
        var (inviter, inviterEntity, _, _) = await PartyOfTwo(kit);
        var (acceptorLeader, _, _, acceptorEntity) = await PartyOfTwo(kit);
        await ClanLeaderLevel5(kit, inviter, inviterEntity);

        Assert.Null(await kit.World.TryCommandChannelAskAsync(inviter, acceptorEntity.Name, default));
        Assert.Single(rec.Of(nameof(IWorldEventPublisher.FanoutCommandChannelAskJoin)));

        rec.Calls.Clear();
        Assert.Null(await kit.World.TryCommandChannelAcceptAsync(acceptorLeader, 1, default));

        Assert.NotEmpty(rec.Of(nameof(IWorldEventPublisher.FanoutCommandChannelOpen)));
        var info = Assert.IsType<CommandChannelInfoMsg>(
            rec.Of(nameof(IWorldEventPublisher.FanoutCommandChannelInfo)).Last()[1]);
        Assert.Equal(2, info.Parties.Length);
        Assert.Equal(4, info.MemberCount);
    }

    [Fact]
    public async Task Oust_removes_second_party_and_closes_window()
    {
        var (kit, rec) = World();
        var (inviter, inviterEntity, _, _) = await PartyOfTwo(kit);
        var (acceptorLeader, _, _, acceptorEntity) = await PartyOfTwo(kit);
        await ClanLeaderLevel5(kit, inviter, inviterEntity);

        Assert.Null(await kit.World.TryCommandChannelAskAsync(inviter, acceptorEntity.Name, default));
        Assert.Null(await kit.World.TryCommandChannelAcceptAsync(acceptorLeader, 1, default));
        rec.Calls.Clear();

        Assert.Null(await kit.World.TryCommandChannelOustAsync(inviter, acceptorLeader.Name, default));
        Assert.NotEmpty(rec.Of(nameof(IWorldEventPublisher.FanoutCommandChannelClose)));
    }

    [Fact]
    public async Task Leaving_CC_commander_party_disbands_command_channel()
    {
        var (kit, rec) = World();
        var (inviter, inviterEntity, inviterMember, inviterMemberEntity) = await PartyOfTwo(kit);
        var (acceptorLeader, acceptorLeaderEntity, acceptorMember, acceptorMemberEntity) = await PartyOfTwo(kit);
        await ClanLeaderLevel5(kit, inviter, inviterEntity);

        Assert.Null(await kit.World.TryCommandChannelAskAsync(inviter, acceptorLeaderEntity.Name, default));
        Assert.Null(await kit.World.TryCommandChannelAcceptAsync(acceptorLeader, 1, default));
        rec.Calls.Clear();

        Assert.Null(await kit.World.TryPartyLeaveAsync(inviterMember, default));
        AssertAllFourReceivedCommandChannelClose(
            rec, inviterEntity, inviterMemberEntity, acceptorLeaderEntity, acceptorMemberEntity);
    }

    [Fact]
    public async Task Leaving_second_party_dissolves_command_channel()
    {
        var (kit, rec) = World();
        var (inviter, inviterEntity, inviterMember, inviterMemberEntity) = await PartyOfTwo(kit);
        var (acceptorLeader, acceptorLeaderEntity, acceptorMember, acceptorMemberEntity) = await PartyOfTwo(kit);
        await ClanLeaderLevel5(kit, inviter, inviterEntity);

        Assert.Null(await kit.World.TryCommandChannelAskAsync(inviter, acceptorLeaderEntity.Name, default));
        Assert.Null(await kit.World.TryCommandChannelAcceptAsync(acceptorLeader, 1, default));
        rec.Calls.Clear();

        Assert.Null(await kit.World.TryPartyLeaveAsync(acceptorLeader, default));
        AssertAllFourReceivedCommandChannelClose(
            rec, inviterEntity, inviterMemberEntity, acceptorLeaderEntity, acceptorMemberEntity);
    }

    [Fact]
    public async Task Commander_chat_reaches_command_channel_members()
    {
        var (kit, rec) = World();
        var (inviter, inviterEntity, _, _) = await PartyOfTwo(kit);
        var (acceptorLeader, _, _, acceptorEntity) = await PartyOfTwo(kit);
        await ClanLeaderLevel5(kit, inviter, inviterEntity);

        Assert.Null(await kit.World.TryCommandChannelAskAsync(inviter, acceptorEntity.Name, default));
        Assert.Null(await kit.World.TryCommandChannelAcceptAsync(acceptorLeader, 1, default));
        rec.Calls.Clear();

        Assert.Null(await kit.World.TrySayAsync(inviter, "cc orders", ChatProtocol.PartyRoomCommander, kit.Now, default));
        Assert.NotEmpty(rec.Of(nameof(IWorldEventPublisher.FanoutCreatureSay)));
    }
}