using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.QaBots.Oracle;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Behaviors;

static class QaPeerApproach
{
    public static async Task<bool> WaitForPeerVisibleAsync(
        QaBehaviorContext observer,
        int peerObjectId,
        TimeSpan budget,
        CancellationToken ct)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow + budget;
        while (DateTimeOffset.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (TryFindEntity(observer, peerObjectId, out _))
                return true;
            await Task.Delay(100, ct);
        }

        return false;
    }

    static bool TryFindEntity(QaBehaviorContext observer, int objectId, out (int X, int Y, int Z) pos)
    {
        foreach (var ent in observer.Bot.ObservationLog.Tracker.Entities.Values)
        {
            if (ent.Despawned || ent.ObjectId != objectId)
                continue;
            pos = (ent.X, ent.Y, ent.Z);
            return true;
        }

        pos = default;
        return false;
    }

    public static async Task<QaActionResult> MoveNearPeerAsync(
        QaBehaviorContext ctx,
        QaBehaviorContext peer,
        CancellationToken ct)
    {
        int tx;
        int ty;
        int tz;
        if (TryFindEntity(ctx, peer.Bot.SelfObjectId, out var seen))
        {
            (tx, ty, tz) = seen;
        }
        else
        {
            var peerSnap = await peer.Channel.ObserveAsync(ct);
            tx = peerSnap.HasFinitePosition ? peerSnap.X : peer.Scenario.SpawnX;
            ty = peerSnap.HasFinitePosition ? peerSnap.Y : peer.Scenario.SpawnY;
            tz = peerSnap.HasFinitePosition ? peerSnap.Z : peer.Scenario.SpawnZ;
        }
        var self = await ctx.Channel.ObserveAsync(ct);
        if (Distance(self.X, self.Y, tx, ty) <= 350)
            return new QaActionResult.Ok("already near peer");
        return await ctx.Channel.MoveToAsync(tx, ty, tz, ctx.CommandBudget, ct);
    }

    static int Distance(int x1, int y1, int x2, int y2)
    {
        long dx = x1 - x2;
        long dy = y1 - y2;
        return (int)Math.Sqrt(dx * dx + dy * dy);
    }
}

static class PartyMobEngage
{
    public static async Task<int> WaitForAttackTargetAsync(
        QaBehaviorContext ctx,
        int templateId,
        TimeSpan budget,
        CancellationToken ct)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow + budget;
        while (DateTimeOffset.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (ctx.Bot.ObservationLog.TryPickAttackTarget(
                    templateId,
                    FightNpcBehavior.MeleePickRange,
                    out int target))
                return target;
            await Task.Delay(250, ct);
        }

        return 0;
    }

    public static async Task<QaActionResult?> MoveToEngageAsync(
        QaBehaviorContext ctx,
        int targetObjectId,
        TimeSpan budget,
        CancellationToken ct)
    {
        if (!ctx.Bot.ObservationLog.TryGetEntityPosition(targetObjectId, out int tx, out int ty, out int tz))
            return null;
        var self = await ctx.Channel.ObserveAsync(ct);
        if (QaPeerApproachDistance(self.X, self.Y, tx, ty) <= FightNpcBehavior.EngageMoveRange)
            return null;
        return await ctx.Channel.MoveToAsync(
            tx, ty, tz, budget, ct, arrivalRadius: FightNpcBehavior.EngageMoveRange);
    }

    public static async Task<QaActionResult> KillTemplateNpcAsync(
        QaBehaviorContext ctx,
        int templateId,
        string timeoutDetail,
        CancellationToken ct)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow + ctx.CommandBudget;
        while (DateTimeOffset.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            TimeSpan remaining = deadline - DateTimeOffset.UtcNow;
            if (remaining <= TimeSpan.Zero)
                break;

            int target = await WaitForAttackTargetAsync(ctx, templateId, remaining, ct);
            if (target <= 0)
                return new QaActionResult.Timeout(timeoutDetail);

            remaining = deadline - DateTimeOffset.UtcNow;
            if (await MoveToEngageAsync(ctx, target, remaining, ct) is { } move && move is not QaActionResult.Ok)
                return move;

            remaining = deadline - DateTimeOffset.UtcNow;
            int killsBefore = ctx.Bot.ObservationLog.Tracker.KillsBySelf;
            var fight = await ctx.Channel.AttackUntilKillAsync(target, remaining, ct);
            if (fight is QaActionResult.Refused)
                return fight;
            if (ctx.Bot.ObservationLog.Tracker.KillsBySelf > killsBefore)
            {
                ctx.ProgressCounter++;
                ctx.Ledger.Note(QaInventoryChangeCause.Loot, "party smoke kill");
                return new QaActionResult.Ok("kill confirmed");
            }

            if (fight is QaActionResult.Timeout)
                await Task.Delay(400, ct);
        }

        return new QaActionResult.Timeout(timeoutDetail);
    }

    /// <summary>
    /// Retail awards one killing blow; party members in range share XP without each earning <see cref="EntityTracker.KillsBySelf"/>.
    /// </summary>
    public static async Task<QaActionResult> FleetAttackUntilTargetDeadAsync(
        IReadOnlyList<QaBehaviorContext> fleet,
        int targetObjectId,
        TimeSpan budget,
        CancellationToken ct)
    {
        if (fleet.Count == 0)
            return new QaActionResult.Refused("bad_request", "fleet empty");

        DateTimeOffset deadline = DateTimeOffset.UtcNow + budget;
        var log = fleet[0].Bot.ObservationLog;
        int killsBefore = fleet.Sum(peer => peer.Bot.ObservationLog.Tracker.KillsBySelf);

        while (DateTimeOffset.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (!log.IsLiveAttackTarget(targetObjectId))
                return new QaActionResult.Ok("target dead or despawned");
            if (fleet.Sum(peer => peer.Bot.ObservationLog.Tracker.KillsBySelf) > killsBefore)
                return new QaActionResult.Ok("kill credited to a party attacker");

            TimeSpan slice = deadline - DateTimeOffset.UtcNow;
            if (slice <= TimeSpan.Zero)
                break;

            TimeSpan burst = slice < TimeSpan.FromSeconds(8) ? slice : TimeSpan.FromSeconds(8);
            var bursts = fleet.Select(peer => peer.Channel.AttackAsync(targetObjectId, burst, ct)).ToArray();
            var results = await Task.WhenAll(bursts);
            if (results.Any(r => r is QaActionResult.Refused))
                return results.First(r => r is QaActionResult.Refused)!;

            await Task.Delay(150, ct);
        }

        return new QaActionResult.Timeout("party kill did not complete before budget");
    }

    static int QaPeerApproachDistance(int x1, int y1, int x2, int y2)
    {
        long dx = x1 - x2;
        long dy = y1 - y2;
        return (int)Math.Sqrt(dx * dx + dy * dy);
    }
}

public sealed class PartyInviteBehavior : IQaBehavior
{
    public string Name => "party_invite";

    public async Task<QaActionResult> ExecuteAsync(QaBehaviorContext ctx, CancellationToken ct)
    {
        int targetBotId = ctx.CurrentStep?.TargetBotId
            ?? throw new InvalidOperationException("party_invite requires targetBotId");
        var peer = ctx.Peer(targetBotId)
            ?? throw new InvalidOperationException($"party_invite: missing bot {targetBotId}");
        return await ctx.PartyClanChannel.PartyInviteAsync(peer.Bot.SelfObjectId, ctx.CommandBudget, ct);
    }
}

public sealed class PartyAnswerBehavior : IQaBehavior
{
    public QaBehaviorActivityExpectation ActivityExpectation => QaBehaviorActivityExpectation.Passive;

    public string Name => "party_answer";

    public async Task<QaActionResult> ExecuteAsync(QaBehaviorContext ctx, CancellationToken ct)
    {
        int inviterBotId = ctx.CurrentStep?.InviterBotId
            ?? throw new InvalidOperationException("party_answer requires inviterBotId");
        var inviter = ctx.Peer(inviterBotId)
            ?? throw new InvalidOperationException($"party_answer: missing bot {inviterBotId}");
        string mode = (ctx.CurrentStep?.PartyResponse ?? "accept").ToLowerInvariant();

        if (mode == "expire")
        {
            await Task.Delay(TimeSpan.FromSeconds(16), ct);
            var snap = await ctx.Channel.ObserveAsync(ct);
            if (snap.InParty)
                return new QaActionResult.Refused("party", "invite should have expired but bot joined a party");
            return new QaActionResult.Ok("party invite expired without joining");
        }

        var ask = await ctx.PartyClanChannel.WaitPartyAskAsync(inviter.Bot.SelfObjectId, ctx.CommandBudget, ct);
        if (ask is null)
            return new QaActionResult.Timeout("no PartyAskJoin from expected inviter");
        if (ask.RequestorObjectId != inviter.Bot.SelfObjectId)
            return new QaActionResult.Refused("party", $"unexpected inviter objectId {ask.RequestorObjectId}");

        int response = mode == "decline" ? 0 : 1;
        return await ctx.PartyClanChannel.PartyAnswerAsync(ask.RequestorObjectId, response, ctx.CommandBudget, ct);
    }
}

public sealed class PartySharedKillBehavior : IQaBehavior
{
    public string Name => "party_shared_kill";

    public async Task<QaActionResult> ExecuteAsync(QaBehaviorContext ctx, CancellationToken ct)
    {
        if (ctx.Bot.BotId != 0)
            return new QaActionResult.Ok("party_shared_kill coordinated on bot 0");

        int templateId = ctx.CurrentStep?.FightNpcTemplateId ?? ctx.Scenario.FightNpcTemplateId
            ?? throw new InvalidOperationException("party_shared_kill requires fightNpcTemplateId");

        DateTimeOffset deadline = DateTimeOffset.UtcNow + ctx.CommandBudget;
        TimeSpan Remaining() => deadline - DateTimeOffset.UtcNow;

        foreach (var peer in ctx.Fleet)
        {
            if (!await WaitForPartyRosterAsync(peer, Remaining(), ct))
                return new QaActionResult.Refused("party", $"bot {peer.Bot.BotId} missing PartyMemberList before shared kill");
            var snap = await peer.Channel.ObserveAsync(ct);
            peer.ExpBeforeStep = snap.Exp;
            peer.LevelBeforeStep = snap.Level;
        }

        int target = await PartyMobEngage.WaitForAttackTargetAsync(ctx, templateId, Remaining(), ct);
        if (target <= 0)
            return new QaActionResult.Timeout("no attack target for party kill");

        foreach (var peer in ctx.Fleet)
        {
            if (await PartyMobEngage.MoveToEngageAsync(peer, target, Remaining(), ct) is { } move
                && move is not QaActionResult.Ok)
                return move;
        }

        var kill = await PartyMobEngage.FleetAttackUntilTargetDeadAsync(ctx.Fleet, target, Remaining(), ct);
        if (kill is not QaActionResult.Ok)
            return kill;

        ctx.ProgressCounter++;
        ctx.Ledger.Note(QaInventoryChangeCause.Loot, "party shared kill");

        await Task.Delay(500, ct);
        var npc = QaNpcRewardOracle.Require(templateId);
        var inRange = ctx.Fleet
            .Select(p => (p.LevelBeforeStep, Damage: 500L))
            .ToList();

        var expected = AcisPartyXpOracle.FromRepo().ExpectedPartyExpByMemberLevel(
            npc.Level, npc.Exp, npc.Sp, inRange, inRange.Sum(m => m.Damage));
        foreach (var peer in ctx.Fleet)
        {
            var snap = await peer.Channel.ObserveAsync(ct);
            long delta = snap.Exp - peer.ExpBeforeStep;
            if (!expected.TryGetValue(peer.LevelBeforeStep, out long want))
                want = 0;
            if (delta != want)
            {
                return new QaActionResult.Refused(
                    "party_xp_mismatch",
                    $"bot {peer.Bot.BotId}: exp +{delta} expected +{want} (aCis party pool; npc {templateId} exp={npc.Exp}; L{peer.LevelBeforeStep})");
            }
        }

        return new QaActionResult.Ok("party xp share matches aCis oracle");
    }

    static async Task<bool> WaitForPartyRosterAsync(QaBehaviorContext peer, TimeSpan budget, CancellationToken ct)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow + budget;
        while (DateTimeOffset.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (peer.Bot.ObservationLog.ContainsOpcodeAfter(0, NetOpcode.PartyMemberList))
                return true;
            await Task.Delay(100, ct);
        }

        return false;
    }
}

public sealed class PartyMoveFarBehavior : IQaBehavior
{
    public string Name => "party_move_far";

    public async Task<QaActionResult> ExecuteAsync(QaBehaviorContext ctx, CancellationToken ct)
    {
        int away = ctx.CurrentStep?.MoveAwayUnits ?? AcisPartyXpOracle.DefaultPartyRange + 400;
        var snap = await ctx.Channel.ObserveAsync(ct);
        int destX = snap.X + away;
        var move = await ctx.Channel.MoveToAsync(destX, snap.Y, snap.Z, ctx.CommandBudget, ct);
        if (move is QaActionResult.Ok)
            ctx.ProgressCounter++;
        return move;
    }
}

public sealed class PartySoloKillNoShareBehavior : IQaBehavior
{
    public string Name => "party_solo_kill_no_share";

    public async Task<QaActionResult> ExecuteAsync(QaBehaviorContext ctx, CancellationToken ct)
    {
        int templateId = ctx.CurrentStep?.FightNpcTemplateId ?? ctx.Scenario.FightNpcTemplateId ?? 18342;
        string? mode = ctx.CurrentStep?.PartyResponse?.ToLowerInvariant();
        if (mode == "verify_peer_no_xp")
        {
            int observerBotId = ctx.CurrentStep?.TargetBotId
                ?? throw new InvalidOperationException("verify_peer_no_xp requires targetBotId on step");
            var observer = ctx.Peer(observerBotId)
                ?? throw new InvalidOperationException($"verify_peer_no_xp: missing bot {observerBotId}");
            long observerExpBefore = (await observer.Channel.ObserveAsync(ct)).Exp;
            var peerKill = await PartyMobEngage.KillTemplateNpcAsync(
                ctx,
                templateId,
                "no solo kill target for peer no-xp check",
                ct);
            if (peerKill is not QaActionResult.Ok)
                return peerKill;
            await Task.Delay(350, ct);
            long observerGained = (await observer.Channel.ObserveAsync(ct)).Exp - observerExpBefore;
            if (observerGained > 0)
                return new QaActionResult.Refused("party_xp", $"peer bot {observerBotId} gained {observerGained} exp while out of range");
            return new QaActionResult.Ok($"peer bot {observerBotId} gained no party exp");
        }

        long expBefore = (await ctx.Channel.ObserveAsync(ct)).Exp;
        var fight = await PartyMobEngage.KillTemplateNpcAsync(ctx, templateId, "no solo kill target", ct);
        if (fight is not QaActionResult.Ok)
            return fight;
        await Task.Delay(350, ct);
        long gained = (await ctx.Channel.ObserveAsync(ct)).Exp - expBefore;

        if (mode == "expect_gain")
        {
            if (gained <= 0)
                return new QaActionResult.Refused("party_xp", "killer gained no exp");
            return new QaActionResult.Ok($"killer exp +{gained}");
        }

        if (gained > 0)
            return new QaActionResult.Refused("party_xp", $"expected no exp share but gained {gained}");
        return new QaActionResult.Ok("no party xp share");
    }
}

public sealed class PartyLeaveBehavior : IQaBehavior
{
    public string Name => "party_leave";

    public async Task<QaActionResult> ExecuteAsync(QaBehaviorContext ctx, CancellationToken ct) =>
        await ctx.PartyClanChannel.PartyLeaveAsync(ctx.CommandBudget, ct);
}

public sealed class ClanCreateExpectBehavior : IQaBehavior
{
    public string Name => "clan_create_expect";

    public async Task<QaActionResult> ExecuteAsync(QaBehaviorContext ctx, CancellationToken ct)
    {
        string name = ctx.CurrentStep?.ClanName
            ?? AcisClanOracle.UniqueClanNameForRun(ctx.RunId, ctx.Bot.BotId);
        string expect = (ctx.CurrentStep?.ClanExpect ?? "ok").ToLowerInvariant();
        var snap = await ctx.Channel.ObserveAsync(ct);
        if (expect == "level")
        {
            string? code = AcisClanOracle.CreateRefuseCode(snap.Level, snap.ClanId is > 0);
            if (code != ClanProtocol.Level)
                return new QaActionResult.Refused("clan", $"expected level refuse at L{snap.Level}, code={code}");
            var result = await ctx.PartyClanChannel.ClanCreateAsync(name, ctx.CommandBudget, ct);
            if (result is QaActionResult.Refused(var c, _) && c == ClanProtocol.Level)
                return new QaActionResult.Ok("clan create refused: level");
            return new QaActionResult.Refused("clan", "expected clan create level refusal");
        }

        var create = await ctx.PartyClanChannel.ClanCreateAsync(name, ctx.CommandBudget, ct);
        if (expect == "ok" && create is QaActionResult.Ok)
            return create;
        if (create is QaActionResult.Refused(var refuse, var detail))
            return new QaActionResult.Refused(refuse, detail);
        return create;
    }
}

public sealed class ClanInviteBehavior : IQaBehavior
{
    public string Name => "clan_invite";

    public async Task<QaActionResult> ExecuteAsync(QaBehaviorContext ctx, CancellationToken ct)
    {
        int targetBotId = ctx.CurrentStep?.TargetBotId
            ?? throw new InvalidOperationException("clan_invite requires targetBotId");
        var peer = ctx.Peer(targetBotId)!;
        _ = await QaPeerApproach.WaitForPeerVisibleAsync(
            ctx,
            peer.Bot.SelfObjectId,
            TimeSpan.FromSeconds(15),
            ct);
        var invite = await ctx.PartyClanChannel.ClanInviteAsync(peer.Bot.SelfObjectId, ctx.CommandBudget, ct);
        if (invite is QaActionResult.Ok)
            return invite;
        if (invite is QaActionResult.Refused(var code, _) &&
            !string.Equals(code, ClanProtocol.Target, StringComparison.Ordinal) &&
            !string.Equals(code, ClanProtocol.TargetClan, StringComparison.Ordinal))
            return invite;

        var near = await QaPeerApproach.MoveNearPeerAsync(ctx, peer, ct);
        if (near is not QaActionResult.Ok)
            return near;
        return await ctx.PartyClanChannel.ClanInviteAsync(peer.Bot.SelfObjectId, ctx.CommandBudget, ct);
    }
}

public sealed class ClanAnswerBehavior : IQaBehavior
{
    public QaBehaviorActivityExpectation ActivityExpectation => QaBehaviorActivityExpectation.Passive;

    public string Name => "clan_answer";

    public async Task<QaActionResult> ExecuteAsync(QaBehaviorContext ctx, CancellationToken ct)
    {
        int leaderBotId = ctx.CurrentStep?.InviterBotId ?? 0;
        var leader = ctx.Peer(leaderBotId)!;
        DateTimeOffset deadline = DateTimeOffset.UtcNow + ctx.CommandBudget;
        while (DateTimeOffset.UtcNow < deadline)
        {
            foreach (var frame in ctx.Bot.ObservationLog.Snapshot())
            {
                if (frame.Opcode != NetOpcode.ClanAskJoin)
                    continue;
                var ask = NetCodec.DecodeClanAskJoin(frame.Payload);
                if (ask.RequestorObjectId != leader.Bot.SelfObjectId)
                    continue;
                return await ctx.PartyClanChannel.ClanAnswerAsync(leader.Bot.SelfObjectId, 1, ctx.CommandBudget, ct);
            }

            await Task.Delay(80, ct);
        }

        return new QaActionResult.Timeout("no clan invite from leader");
    }
}

public sealed class ClanLeaderLeaveRefusedBehavior : IQaBehavior
{
    public string Name => "clan_leader_leave_refused";

    public async Task<QaActionResult> ExecuteAsync(QaBehaviorContext ctx, CancellationToken ct)
    {
        var result = await ctx.PartyClanChannel.ClanLeaveAsync(ctx.CommandBudget, ct);
        if (result is QaActionResult.Refused(var code, _) && code == AcisClanOracle.LeaderLeaveRefuseCode)
            return new QaActionResult.Ok("clan leader leave refused");
        return new QaActionResult.Refused("clan", $"expected {AcisClanOracle.LeaderLeaveRefuseCode}, got {result}");
    }
}

public sealed class ClanMemberLeaveBehavior : IQaBehavior
{
    public string Name => "clan_member_leave";

    public async Task<QaActionResult> ExecuteAsync(QaBehaviorContext ctx, CancellationToken ct)
    {
        var before = await ctx.Channel.ObserveAsync(ct);
        if (before.ClanId is null or 0)
            return new QaActionResult.Refused("clan", "not in clan before leave");
        return await ctx.PartyClanChannel.ClanLeaveAsync(ctx.CommandBudget, ct);
    }
}

public sealed class ClanInviteExpectJoinPenaltyBehavior : IQaBehavior
{
    public string Name => "clan_invite_expect_join_penalty";

    public async Task<QaActionResult> ExecuteAsync(QaBehaviorContext ctx, CancellationToken ct)
    {
        int targetBotId = ctx.CurrentStep?.TargetBotId
            ?? throw new InvalidOperationException("clan_invite_expect_join_penalty requires targetBotId");
        var peer = ctx.Peer(targetBotId)!;
        _ = await QaPeerApproach.WaitForPeerVisibleAsync(ctx, peer.Bot.SelfObjectId, TimeSpan.FromSeconds(15), ct);
        var invite = await ctx.PartyClanChannel.ClanInviteAsync(peer.Bot.SelfObjectId, ctx.CommandBudget, ct);
        if (invite is QaActionResult.Refused(var code, _) && code == ClanProtocol.JoinPenalty)
            return new QaActionResult.Ok("clan join penalty blocks reinvite (aCis)");
        return new QaActionResult.Refused("clan", $"expected {ClanProtocol.JoinPenalty} on reinvite, got {invite}");
    }
}

public sealed class ClanAssertMemberBehavior : IQaBehavior
{
    public string Name => "clan_assert_member";

    public async Task<QaActionResult> ExecuteAsync(QaBehaviorContext ctx, CancellationToken ct)
    {
        _ = ct;
        var snap = await ctx.Channel.ObserveAsync(ct);
        if (snap.ClanId is > 0)
            return new QaActionResult.Ok($"clan id {snap.ClanId}");
        return new QaActionResult.Refused("clan", "expected clan membership after relog/persist");
    }
}

public sealed class ClanDissolveBehavior : IQaBehavior
{
    public string Name => "clan_dissolve";

    public async Task<QaActionResult> ExecuteAsync(QaBehaviorContext ctx, CancellationToken ct) =>
        await ctx.PartyClanChannel.ClanDissolveAsync(ctx.CommandBudget, ct);
}

public sealed class ClanAssertNoClanBehavior : IQaBehavior
{
    public string Name => "clan_assert_no_clan";

    public async Task<QaActionResult> ExecuteAsync(QaBehaviorContext ctx, CancellationToken ct)
    {
        var result = await ctx.Channel.RelogAsync(ctx.CommandBudget, ct);
        if (result is not QaActionResult.Ok)
            return result;
        var snap = await ctx.Channel.ObserveAsync(ct);
        if (snap.ClanId is null or 0)
            return new QaActionResult.Ok("no clan after zone restart + dissolve");
        return new QaActionResult.Refused("clan", $"clan member lost not persisted correctly: clanId={snap.ClanId}");
    }
}