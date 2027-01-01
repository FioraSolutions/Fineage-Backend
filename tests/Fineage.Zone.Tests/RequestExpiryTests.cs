using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Net;
using Fineage.Zone.Requests;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// The one ask timeout of Mobius CT0 Interlude: <c>Player.REQUEST_TIMEOUT = 15</c>
/// (<c>entity/actor/Player.java:396</c>), refreshed by <c>onTransactionRequest</c> (<c>Player.java:5852</c>) and read by
/// <c>isProcessingRequest</c> / <c>isRequestExpired</c> (<c>Player.java:5835, 5862</c>). Trade, party, clan, duel and
/// alliance asks all live on the world's one request board and the one <c>request-expiry</c> stage of the live
/// scheduler (<see cref="ZoneWorld.RunStepForTest"/> runs that scheduler, not the test-only combat aggregate), so each of
/// them lapses on the same clock, tells the asker with the line of that ask kind, and keeps the target blocked only
/// while the ask is live.
/// </summary>
[Trait("Category", "Integration")]
public sealed class RequestExpiryTests
{
    static (NetTestKit Kit, NetBridgeRecorder Rec) World()
    {
        // Empty geo keeps the retail peace tables out of the fixture, the same way NetDuelTests opens its bench.
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, geo: Fineage.Zone.Geo.GeoEngine.Empty);
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        return (kit, rec);
    }

    /// <summary>Moves the clock past the ask deadline and runs the simulation stage that expires asks.</summary>
    static void PastTheDeadline(NetTestKit kit)
    {
        kit.AdvanceToTickCovering(kit.Now.ToUnixTimeMilliseconds() + RequestProtocol.TimeoutMs);
        kit.World.RunSimulationStep();
    }

    static SystemMessageMsg LastLine(NetBridgeRecorder rec, int objectId) =>
        Assert.IsType<SystemMessageMsg>(rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage))
            .Where(call => ((IReadOnlyList<int>)call[0]).Contains(objectId))
            .Last()[1]);

    [Fact]
    public async Task A_trade_ask_nobody_answers_tells_the_requestor_with_119()
    {
        var (kit, rec) = World();
        var (seller, sellerEntity) = await kit.EnterAsync(classId: 0);
        var (buyer, buyerEntity) = await kit.EnterAsync(classId: 1);

        Assert.Null(await kit.World.TryTradeRequestAsync(
            seller, new TradeRequestMsg { TargetObjectId = buyerEntity.ObjectId }, default));

        PastTheDeadline(kit);

        var line = LastLine(rec, sellerEntity.ObjectId);
        Assert.Equal(RequestProtocol.SysMsgTradeRequestExpired, line.Id);
        Assert.Equal(buyerEntity.Name, Assert.Single(line.Params));
        Assert.Empty(kit.World.PendingRequests);
    }

    [Fact]
    public async Task A_party_invite_nobody_answers_tells_the_inviter_with_135()
    {
        var (kit, rec) = World();
        var (inviter, inviterEntity) = await kit.EnterAsync();
        var (invitee, inviteeEntity) = await kit.EnterAsync();

        Assert.Null(await kit.World.TryPartyInviteAsync(inviter, inviteeEntity.ObjectId, 0, default));

        PastTheDeadline(kit);

        var line = LastLine(rec, inviterEntity.ObjectId);
        Assert.Equal(RequestProtocol.SysMsgPartyInviteExpired, line.Id);
        Assert.Equal(inviteeEntity.Name, Assert.Single(line.Params));
        Assert.Empty(kit.World.PendingRequests);

        // Mobius clears the ask on the same timer, so the late "yes" finds nothing to answer.
        Assert.Equal("party_invite", await kit.World.TryPartyAnswerAsync(invitee, inviterEntity.ObjectId, 1, default));
    }

    [Fact]
    public async Task A_party_invite_accepted_after_the_deadline_opens_no_party()
    {
        var (kit, _) = World();
        var (inviter, inviterEntity) = await kit.EnterAsync();
        var (invitee, inviteeEntity) = await kit.EnterAsync();

        Assert.Null(await kit.World.TryPartyInviteAsync(inviter, inviteeEntity.ObjectId, 0, default));

        // The answer arrives after the deadline but before the expiry stage ran: Mobius isRequestExpired refuses it.
        kit.AdvanceToTickCovering(kit.Now.ToUnixTimeMilliseconds() + RequestProtocol.TimeoutMs);
        Assert.Equal("party_invite", await kit.World.TryPartyAnswerAsync(invitee, inviterEntity.ObjectId, 1, default));
    }

    [Fact]
    public async Task A_clan_invite_nobody_answers_tells_the_inviter_with_224()
    {
        var (kit, rec) = World();
        var (leader, leaderEntity) = await kit.EnterAsync(level: 10);
        var (member, memberEntity) = await kit.EnterAsync(level: 1);

        Assert.Null(await kit.World.TryClanCreateAsync(
            leader, new ClanCreateRequestMsg { Name = "Askers" }, kit.Now, default));
        Assert.Null(await kit.World.TryClanInviteAsync(
            leader, new ClanInviteRequestMsg { TargetObjectId = memberEntity.ObjectId }, kit.Now, default));

        PastTheDeadline(kit);

        var line = LastLine(rec, leaderEntity.ObjectId);
        Assert.Equal(RequestProtocol.SysMsgClanInviteExpired, line.Id);
        Assert.Equal(memberEntity.Name, Assert.Single(line.Params));
        Assert.Empty(kit.World.PendingRequests);
    }

    [Fact]
    public async Task A_duel_challenge_nobody_answers_tells_the_challenger_with_1931()
    {
        var (kit, rec) = World();
        var (challenger, challengerEntity) = await kit.EnterAsync(classId: 0,
            x: NetTestKit.CombatX, y: NetTestKit.CombatY, z: NetTestKit.CombatZ);
        var (target, targetEntity) = await kit.EnterAsync(classId: 1,
            x: NetTestKit.CombatX + 100, y: NetTestKit.CombatY, z: NetTestKit.CombatZ);

        Assert.Null(await kit.World.TryDuelCommandAsync(challenger,
            new DuelCommandNetMsg { Kind = DuelCommandKind.Request, TargetName = targetEntity.Name }, default));

        PastTheDeadline(kit);

        var line = LastLine(rec, challengerEntity.ObjectId);
        Assert.Equal(RequestProtocol.SysMsgDuelDeclined, line.Id);
        Assert.Equal(targetEntity.Name, Assert.Single(line.Params));
        Assert.Empty(kit.World.PendingRequests);
    }

    [Fact]
    public async Task A_party_invite_at_a_busy_target_is_refused_with_153_whether_or_not_the_inviter_leads_a_party()
    {
        var (kit, rec) = World();
        var (first, firstEntity) = await kit.EnterAsync();
        var (second, secondEntity) = await kit.EnterAsync();
        var (third, thirdEntity) = await kit.EnterAsync();
        var (target, targetEntity) = await kit.EnterAsync();
        var (loner, lonerEntity) = await kit.EnterAsync();

        // The target waits on an unanswered trade ask, so it isProcessingRequest.
        Assert.Null(await kit.World.TryTradeRequestAsync(
            third, new TradeRequestMsg { TargetObjectId = targetEntity.ObjectId }, default));

        // RequestJoinParty.java:164-171 refuses a busy target with 153 before it looks at the inviter's party.
        Assert.Equal("party_busy", await kit.World.TryPartyInviteAsync(loner, targetEntity.ObjectId, 0, default));
        var busy = LastLine(rec, lonerEntity.ObjectId);
        Assert.Equal(RequestProtocol.SysMsgTargetBusy, busy.Id);
        Assert.Equal(targetEntity.Name, Assert.Single(busy.Params));

        Assert.Null(await kit.World.TryPartyInviteAsync(first, secondEntity.ObjectId, 0, default));
        Assert.Null(await kit.World.TryPartyAnswerAsync(second, firstEntity.ObjectId, 1, default));
        Assert.Equal("party_busy", await kit.World.TryPartyInviteAsync(first, targetEntity.ObjectId, 0, default));
        busy = LastLine(rec, firstEntity.ObjectId);
        Assert.Equal(RequestProtocol.SysMsgTargetBusy, busy.Id);
        Assert.Equal(targetEntity.Name, Assert.Single(busy.Params));

        // The refused invites recorded nothing: the board still holds only the trade ask the target waits on.
        Assert.DoesNotContain(kit.World.PendingRequests, p => p.Kind == RequestKind.Party);
    }

    [Fact]
    public async Task An_asker_that_still_waits_is_refused_with_164_and_holds_one_ask_only()
    {
        var (kit, rec) = World();
        var (inviter, inviterEntity) = await kit.EnterAsync();
        var (trader, traderEntity) = await kit.EnterAsync();
        var (target, targetEntity) = await kit.EnterAsync();

        // The inviter waits on an unanswered trade ask; RequestJoinParty.java:158-162 refuses it with 164.
        Assert.Null(await kit.World.TryTradeRequestAsync(
            inviter, new TradeRequestMsg { TargetObjectId = traderEntity.ObjectId }, default));

        Assert.Equal("party_waiting", await kit.World.TryPartyInviteAsync(inviter, targetEntity.ObjectId, 0, default));
        var waiting = LastLine(rec, inviterEntity.ObjectId);
        Assert.Equal(RequestProtocol.SysMsgWaitingForReply, waiting.Id);

        var only = Assert.Single(kit.World.PendingRequests);
        Assert.Equal((RequestKind.Trade, inviterEntity.ObjectId), (only.Kind, only.RequestorObjectId));
    }

    [Fact]
    public async Task A_player_who_leaves_the_world_cancels_the_asks_it_sent_and_received()
    {
        var (kit, _) = World();
        var (inviter, inviterEntity) = await kit.EnterAsync();
        var (invitee, inviteeEntity) = await kit.EnterAsync();

        Assert.Null(await kit.World.TryPartyInviteAsync(inviter, inviteeEntity.ObjectId, 0, default));
        Assert.Single(kit.World.PendingRequests);

        // The target leaves: Mobius Player.deleteMe clears its active requester.
        await kit.World.LeaveAsync(invitee, default);
        Assert.Empty(kit.World.PendingRequests);

        // The asker leaves: nobody can answer for it, and the next ask is not blocked by a dead one.
        var (other, otherEntity) = await kit.EnterAsync();
        Assert.Null(await kit.World.TryPartyInviteAsync(inviter, otherEntity.ObjectId, 0, default));
        await kit.World.LeaveAsync(inviter, default);
        Assert.Empty(kit.World.PendingRequests);
    }

    [Fact]
    public async Task A_clan_invitee_who_leaves_still_tells_the_inviter_it_declined_and_leaves_no_ask_behind()
    {
        var (kit, rec) = World();
        var (leader, leaderEntity) = await kit.EnterAsync(level: 10);
        var (member, memberEntity) = await kit.EnterAsync(level: 1);
        Assert.Null(await kit.World.TryClanCreateAsync(
            leader, new ClanCreateRequestMsg { Name = "Leavers" }, kit.Now, default));
        Assert.Null(await kit.World.TryClanInviteAsync(
            leader, new ClanInviteRequestMsg { TargetObjectId = memberEntity.ObjectId }, kit.Now, default));

        await kit.World.LeaveAsync(member, default);

        // The clan leave handler reads the ask before the one board cleanup drops it.
        Assert.Equal(ClanProtocol.InviteDeclinedRequestor, LastLine(rec, leaderEntity.ObjectId).Id);
        Assert.Empty(kit.World.PendingRequests);
    }

    [Fact]
    public async Task An_alliance_invite_nobody_answers_tells_the_inviter_with_477()
    {
        var (kit, rec) = World();
        async Task<(ZoneSession Leader, ZoneEntity LeaderEntity, int ClanId)> LeaderOf(string name)
        {
            var (leader, entity) = await kit.EnterAsync(level: 40);
            Assert.Null(await kit.World.TryClanCreateAsync(leader, new ClanCreateRequestMsg { Name = name }, kit.Now, default));
            Assert.True(kit.World.SetClanLevel(entity.ClanId, 5));
            return (leader, entity, entity.ClanId);
        }

        var asker = await LeaderOf("Askers");
        var asked = await LeaderOf("Asked");
        Assert.Null(kit.World.CreateAlly(asker.Leader, "Wolves"));
        Assert.Null(await kit.World.TryPledgeCommandAsync(asker.Leader,
            new PledgeCommandNetMsg { Kind = PledgeCommandKind.AllyInvite, TargetObjectId = asked.LeaderEntity.ObjectId }, kit.Now, default));
        Assert.Equal(RequestKind.Ally, Assert.Single(kit.World.PendingRequests).Kind);

        PastTheDeadline(kit);

        Assert.Equal(RequestProtocol.SysMsgAllyInviteExpired, LastLine(rec, asker.LeaderEntity.ObjectId).Id);
        Assert.Empty(kit.World.PendingRequests);
    }

    [Fact]
    public async Task An_expired_ask_frees_the_target_for_the_next_one()
    {
        var (kit, _) = World();
        var (first, _) = await kit.EnterAsync();
        var (second, secondEntity) = await kit.EnterAsync();
        var (target, targetEntity) = await kit.EnterAsync();

        Assert.Null(await kit.World.TryTradeRequestAsync(
            first, new TradeRequestMsg { TargetObjectId = secondEntity.ObjectId }, default));

        PastTheDeadline(kit);

        // The target of the lapsed trade can be asked by somebody else right away.
        Assert.Null(await kit.World.TryPartyInviteAsync(second, targetEntity.ObjectId, 0, default));
        Assert.Equal(targetEntity.ObjectId, Assert.Single(kit.World.PendingRequests).TargetObjectId);
    }
}
