using Fineage.LoadTest.Bot;
using Fineage.LoadTest.Travel;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.QaBots.Motors;
using Fineage.QaBots.Navigation;

namespace Fineage.QaBots.Sdk;

public sealed partial class QaActionChannel : IQaActionChannel
{
    readonly FineageBotClient _bot;
    readonly BotMotorProtocol _motorProtocol;
    readonly List<QaPendingCommand> _pending = [];

    public QaActionChannel(
        FineageBotClient bot,
        QaTraceRingBuffer trace,
        QaGroundLootIgnore? groundLootIgnore = null,
        QaUnreachableHuntTargetIgnore? unreachableHuntTargets = null,
        QaFailedMoveCoordinateIgnore? failedMoveCoordinates = null,
        QaPickupRequestPacer? pickupPacer = null,
        TimeProvider? time = null,
        NavigationHotspotStore? navigationHotspots = null,
        string? botDisplayName = null)
    {
        _bot = bot;
        Trace = trace;
        Time = time ?? TimeProvider.System;
        GroundLootIgnore = groundLootIgnore ?? new QaGroundLootIgnore();
        FailedMoveCoordinates = failedMoveCoordinates ?? new QaFailedMoveCoordinateIgnore();
        UnreachableHuntTargets = unreachableHuntTargets ?? new QaUnreachableHuntTargetIgnore();
        PickupPacer = pickupPacer ?? new QaPickupRequestPacer(Time);
        _motorProtocol = new BotMotorProtocol(
            _bot,
            trace,
            Time,
            GroundLootIgnore,
            UnreachableHuntTargets,
            PickupPacer,
            FailedMoveCoordinates);
        var gatekeeperTravel = new QaWorldRouteGatekeeperTravel(this, TimeSpan.FromMinutes(6));
        StuckLocationTracker? hotspotTracker = navigationHotspots is null
            ? null
            : new StuckLocationTracker(
                navigationHotspots,
                string.IsNullOrWhiteSpace(botDisplayName) ? $"bot-{bot.BotId}" : botDisplayName);
        Motors = new MotorArbiter(_motorProtocol, gatekeeperTravel, hotspotTracker);
    }

    public QaGroundLootIgnore GroundLootIgnore { get; }

    public QaFailedMoveCoordinateIgnore FailedMoveCoordinates { get; }

    public QaUnreachableHuntTargetIgnore UnreachableHuntTargets { get; }

    public QaPickupRequestPacer PickupPacer { get; }

    public MotorArbiter Motors { get; }

    public bool IsSitting => _motorProtocol.IsSitting;

    public void RefreshMotorMonitor() => _motorProtocol.NoteObservationFrames();

    public bool PollIncomingAttack(out int attackerObjectId) =>
        _motorProtocol.PollIncomingAttack(out attackerObjectId);

    public int? PickNearestGroundLoot(int maxRange) => PickNearestLootTarget(maxRange);

    public bool IsLootPickupBlocked(int groundObjectId) => IsLootPickupBlocked(groundObjectId, Time.GetUtcNow());

    public bool IsLootPickupBlocked(int groundObjectId, DateTimeOffset now)
    {
        if (GroundLootIgnore.IsPickupBlocked(groundObjectId, now))
            return true;
        if (!_bot.IsSessionPickupBlocked(groundObjectId, now))
            return false;
        SyncSessionPickupBlock(groundObjectId, now);
        return true;
    }

    public void SyncSessionPickupBlock(int groundObjectId, DateTimeOffset? now = null)
    {
        DateTimeOffset at = now ?? Time.GetUtcNow();
        if (TryGetGroundItemPosition(groundObjectId, out int gx, out int gy, out int gz))
            GroundLootIgnore.ApplySessionWireBlock(groundObjectId, at, gx, gy, gz);
        else
            GroundLootIgnore.ApplySessionWireBlock(groundObjectId, at);
        _motorProtocol.NotifySessionPickupWireBlocked(groundObjectId);
    }

    public int? PickNearestLootTarget(int maxRange)
    {
        PruneGroundLootIgnores();
        foreach (int objectId in _bot.ObservationLog.ListGroundItemsInRange(maxRange))
        {
            if (IsLootPickupBlocked(objectId))
                continue;
            if (_bot.ObservationLog.TryGetGroundItemPosition(objectId, out int gx, out int gy, out int gz)
                && GroundLootIgnore.IsPositionIgnored(gx, gy, gz, Time))
                continue;
            return objectId;
        }

        return null;
    }

    internal TimeProvider Time { get; }

    void PruneGroundLootIgnores() => GroundLootIgnore.Prune(Time);

    public void IgnoreGroundLoot(int groundObjectId, TimeSpan? ttl = null) =>
        GroundLootIgnore.Ignore(groundObjectId, ttl ?? QaGroundLootIgnore.DefaultIgnoreTtl, Time);

    public void RecordFailedGroundLoot(int groundObjectId, TimeSpan? ttl = null)
    {
        _ = ttl;
        if (TryGetGroundItemPosition(groundObjectId, out int gx, out int gy, out int gz))
            GroundLootIgnore.CompletePickupWithoutGain(groundObjectId, Time, gx, gy, gz);
        else
            GroundLootIgnore.CompletePickupWithoutGain(groundObjectId, Time);
    }

    public bool TryGetGroundItemPosition(int groundObjectId, out int x, out int y, out int z) =>
        _bot.ObservationLog.TryGetGroundItemPosition(groundObjectId, out x, out y, out z);

    public int BotId => _bot.BotId;
    public QaTraceRingBuffer Trace { get; }
    public IReadOnlyList<QaPendingCommand> PendingCommands => _pending;

    public Task<QaWorldSnapshot> ObserveAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(QaWorldProjector.Project(_bot));
    }

    public async Task<QaActionResult> MoveToAsync(
        int x, int y, int z, TimeSpan budget, CancellationToken ct, int arrivalRadius = 200)
    {
        _ = budget;
        _ = arrivalRadius;
        TrackPending("move", budget, $"{x},{y},{z}");
        try
        {
            var move = await Motors.MoveToAsync(x, y, z, ct);
            return move.ToActionResult();
        }
        finally
        {
            DropPending("move");
        }
    }

    public Task<QaActionResult> AttackAsync(int targetObjectId, TimeSpan budget, CancellationToken ct) =>
        AttackCoreAsync(targetObjectId, budget, ct, completeOnAttackFanout: true);

    public Task<QaActionResult> AttackUntilKillAsync(int targetObjectId, TimeSpan budget, CancellationToken ct) =>
        AttackCoreAsync(targetObjectId, budget, ct, completeOnAttackFanout: false);

    async Task<QaActionResult> AttackCoreAsync(
        int targetObjectId,
        TimeSpan budget,
        CancellationToken ct,
        bool completeOnAttackFanout)
    {
        if (_bot.Stats.Disconnected)
            return new QaActionResult.Refused("disconnect", "zone session closed");

        TrackPending("attack", budget, $"target={targetObjectId}");
        try
        {
            Trace.Record("out", nameof(NetOpcode.SelectTarget), $"target={targetObjectId}", DateTimeOffset.UtcNow);
            await _bot.SendZoneAsync(
                NetOpcode.SelectTarget,
                NetCodec.EncodeSelectTarget(new SelectTargetNetMsg { TargetObjectId = targetObjectId }),
                ct);
            Trace.Record("out", nameof(NetOpcode.AttackRequest), $"target={targetObjectId}", DateTimeOffset.UtcNow);
            await _bot.SendTrackedZoneAsync(
                NetOpcode.AttackRequest,
                NetCodec.EncodeAttackRequest(new AttackRequestNetMsg { TargetObjectId = targetObjectId }),
                ct,
                targetObjectId);
            int killsBefore = _bot.ObservationLog.Tracker.KillsBySelf;
            int mark = _bot.ObservationLog.FrameCount;
            return await WaitUntilAsync(
                budget,
                ct,
                () =>
                {
                    if (_bot.Stats.Disconnected)
                        return new QaActionResult.Refused("disconnect", "zone session closed");
                    if (_bot.ObservationLog.Tracker.KillsBySelf > killsBefore)
                        return new QaActionResult.Ok("kill observed");
                    if (completeOnAttackFanout
                        && !_bot.ObservationLog.Tracker.HasPending(NetOpcode.AttackRequest, DateTimeOffset.UtcNow))
                    {
                        return new QaActionResult.Ok("attack fanout observed");
                    }

                    if (_bot.ObservationLog.ContainsRejectAfter(mark, out string? code))
                        return new QaActionResult.Refused(code ?? "reject", "attack rejected");
                    return null;
                },
                completeOnAttackFanout ? "no AttackState or kill observed" : "no kill observed");
        }
        finally
        {
            DropPending("attack");
        }
    }

    public async Task<QaActionResult> PickupAsync(int groundObjectId, TimeSpan budget, CancellationToken ct)
    {
        long adenaBefore = _bot.Bag.Adena;
        int itemsBefore = _bot.Bag.Items.Count;
        TrackPending("pickup", budget, $"ground={groundObjectId}");
        if (!await SendPickupRequestAsync(groundObjectId, ct).ConfigureAwait(false))
            return new QaActionResult.Refused("pickup_capped", "pickup send blocked by session cap");
        return await WaitUntilAsync(
            budget,
            ct,
            () =>
            {
                if (_bot.Bag.Adena > adenaBefore || _bot.Bag.Items.Count > itemsBefore)
                    return new QaActionResult.Ok("inventory grew after pickup");
                if (_bot.ObservationLog.ContainsRejectAfter(0, out string? code))
                    return new QaActionResult.Refused(code ?? "reject", "pickup rejected");
                return null;
            },
            "inventory did not change after pickup");
    }

    public async Task<QaActionResult> UseItemAsync(int inventoryObjectId, TimeSpan budget, CancellationToken ct)
    {
        var before = QaWorldProjector.Project(_bot);
        int equippedBefore = before.Inventory.Equipped.Count;
        TrackPending("use_item", budget, $"object={inventoryObjectId}");
        Trace.Record("out", nameof(NetOpcode.UseItem), $"object={inventoryObjectId}", DateTimeOffset.UtcNow);
        await _bot.SendZoneAsync(
            NetOpcode.UseItem,
            NetCodec.EncodeUseItem(new UseItemNetMsg { ObjectId = inventoryObjectId }),
            ct);
        return await WaitUntilAsync(
            budget,
            ct,
            () =>
            {
                var now = QaWorldProjector.Project(_bot);
                if (now.Inventory.Equipped.Count > equippedBefore)
                    return new QaActionResult.Ok("equipped slot count increased");
                if (EquippedSignature(now) != EquippedSignature(before))
                    return new QaActionResult.Ok("paperdoll changed");
                if (_bot.ObservationLog.ContainsRejectAfter(0, out string? code))
                    return new QaActionResult.Refused(code ?? "reject", "use_item rejected");
                return null;
            },
            "paperdoll did not change after UseItem");
    }

    public async Task<QaActionResult> SitRestAsync(TimeSpan budget, CancellationToken ct)
    {
        TrackPending("rest", budget, "sit");
        DateTimeOffset deadline = DateTimeOffset.UtcNow + budget;
        QaActionResult? lastRefused = null;
        while (DateTimeOffset.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            TimeSpan slice = deadline - DateTimeOffset.UtcNow;
            if (slice > TimeSpan.FromSeconds(4))
                slice = TimeSpan.FromSeconds(4);

            int mark = _bot.ObservationLog.FrameCount;
            Trace.Record("out", nameof(NetOpcode.RequestActionUse), "action=sit", DateTimeOffset.UtcNow);
            await _bot.SendZoneAsync(
                NetOpcode.RequestActionUse,
                NetCodec.EncodeActionUse(new ActionUseNetMsg { ActionId = 0 }),
                ct);

            var sliceResult = await WaitUntilAsync(
                slice,
                ct,
                () =>
                {
                    if (_bot.ObservationLog.ContainsOpcodeAfter(mark, NetOpcode.ChangeWaitType))
                        return new QaActionResult.Ok("sit ChangeWaitType observed");
                    if (_bot.ObservationLog.ContainsOpcodeAfter(mark, NetOpcode.SocialAction))
                        return new QaActionResult.Ok("social action observed");
                    if (_bot.ObservationLog.ContainsRejectAfter(mark, out string? code))
                        return new QaActionResult.Refused(code ?? "reject", "sit rejected");
                    return null;
                },
                "sit slice");

            if (sliceResult is QaActionResult.Ok)
            {
                _pending.RemoveAll(p => p.Name == "rest");
                return sliceResult;
            }

            if (sliceResult is QaActionResult.Refused(var rCode, var detail))
            {
                lastRefused = sliceResult;
                if (rCode == "action_blocked")
                {
                    await Task.Delay(750, ct);
                    continue;
                }

                return sliceResult;
            }
        }

        _pending.RemoveAll(p => p.Name == "rest");
        return lastRefused ?? new QaActionResult.Timeout("rest did not observe sit feedback");
    }

    public async Task<QaActionResult> ReviveToVillageAsync(TimeSpan budget, CancellationToken ct)
    {
        TrackPending("revive", budget, "village");
        int mark = _bot.ObservationLog.FrameCount;
        Trace.Record("out", nameof(NetOpcode.ReviveRequest), "action=village", DateTimeOffset.UtcNow);
        await _bot.SendZoneAsync(
            NetOpcode.ReviveRequest,
            NetCodec.EncodeReviveRequest(new ReviveRequestNetMsg { Action = DeathProtocol.ReviveToVillage }),
            ct);

        QaActionResult reviveResult = await WaitUntilAsync(
            budget,
            ct,
            () =>
            {
                var snap = QaWorldProjector.Project(_bot);
                if (snap.MaxHp > 0 && snap.CurHp > 0)
                    return new QaActionResult.Ok("revived to village");
                if (_bot.ObservationLog.ContainsOpcodeAfter(mark, NetOpcode.Revive))
                    return new QaActionResult.Ok("revive opcode observed");
                if (_bot.ObservationLog.ContainsOpcodeAfter(mark, NetOpcode.TeleportToLocation))
                    return new QaActionResult.Ok("revive teleport observed");
                if (_bot.ObservationLog.ContainsRejectAfter(mark, out string? code))
                    return new QaActionResult.Refused(code ?? "reject", "revive rejected");
                return null;
            },
            "revive to village timed out");

        if (reviveResult is QaActionResult.Ok)
        {
            await _bot.CompleteClientTeleportAppearingAsync(ct, "revive_to_village").ConfigureAwait(false);
        }

        return reviveResult;
    }

    public async Task<QaActionResult> RelogAsync(TimeSpan budget, CancellationToken ct)
    {
        var before = QaWorldProjector.Project(_bot);
        int frameBefore = _bot.ObservationLog.FrameCount;
        TrackPending("relog", budget, "");
        Trace.Record("out", "Relog", "session restart", DateTimeOffset.UtcNow);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linked.CancelAfter(budget);
        try
        {
            await _bot.RelogAsync(linked.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new QaActionResult.Timeout("relog handshake exceeded budget");
        }
        catch (TimeoutException ex)
        {
            return new QaActionResult.Timeout(ex.Message);
        }

        return await WaitUntilAsync(
            TimeSpan.FromSeconds(Math.Min(15, budget.TotalSeconds)),
            ct,
            () =>
            {
                if (_bot.ObservationLog.FrameCount > frameBefore && _bot.SelfObjectId != 0)
                {
                    var after = QaWorldProjector.Project(_bot);
                    if (after.Level == before.Level)
                        return new QaActionResult.Ok("relog completed");
                }

                return null;
            },
            "enter world after relog not observed");
    }

    public async Task<QaActionResult> QuestDialogAsync(
        int npcTemplateId,
        int questId,
        int? expectCond,
        int? expectItemId,
        string? linkLabelContains,
        TimeSpan budget,
        CancellationToken ct)
    {
        const int talkRange = 250;
        DateTimeOffset deadline = DateTimeOffset.UtcNow + budget;
        int pages = 0;
        const int maxPages = 20;
        var followed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        while (DateTimeOffset.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (_bot.Stats.Disconnected)
                return new QaActionResult.Refused("disconnect", "zone session closed");

            if (!TryResolveNpc(npcTemplateId, talkRange, out int npcObjectId, out int dist))
                return new QaActionResult.Timeout($"npc template {npcTemplateId} not in range");

            if (dist > talkRange - 20)
            {
                if (_bot.ObservationLog.TryGetEntityPosition(npcObjectId, out int nx, out int ny, out int nz))
                {
                    var move = await MoveToAsync(nx, ny, nz, TimeSpan.FromSeconds(Math.Min(8, (deadline - DateTimeOffset.UtcNow).TotalSeconds)), ct);
                    if (move is QaActionResult.Refused)
                        return move;
                }

                continue;
            }

            break;
        }

        if (!TryResolveNpc(npcTemplateId, talkRange, out int resolvedNpc, out _))
            return new QaActionResult.Timeout($"npc template {npcTemplateId} not in range");

        int talkFrame = _bot.ObservationLog.FrameCount;
        int htmlBeforeTalk = _bot.ObservationLog.NpcHtmlRevision(resolvedNpc);
        TrackPending("talk", budget, $"npc={npcTemplateId} object={resolvedNpc}");
        Trace.Record("out", nameof(NetOpcode.NpcTalk), $"npc={resolvedNpc}", DateTimeOffset.UtcNow);
        await _bot.SendZoneAsync(
            NetOpcode.NpcTalk,
            NetCodec.EncodeNpcTalk(new NpcTalkNetMsg { NpcObjectId = resolvedNpc }),
            ct);

        var opened = await WaitForNpcPageAsync(
            resolvedNpc, talkFrame, htmlBeforeTalk, questId, expectCond, expectItemId, TimeSpan.FromSeconds(12), ct);
        if (opened is not QaActionResult.Ok)
            return opened;

        pages++;
        if (expectCond is int afterTalkGoal && MeetsQuestGoal(questId, afterTalkGoal, expectItemId))
            return new QaActionResult.Ok($"quest {questId} cond>={afterTalkGoal}");

        async Task<QaActionResult?> TryGoalAfterPageAsync()
        {
            if (expectCond is not int goal)
                return null;
            var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(4);
            while (DateTimeOffset.UtcNow < deadline)
            {
                ct.ThrowIfCancellationRequested();
                if (MeetsQuestGoal(questId, goal, expectItemId))
                    return new QaActionResult.Ok($"quest {questId} cond>={goal}");
                await Task.Delay(50, ct);
            }

            return null;
        }

        while (DateTimeOffset.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (_bot.Stats.Disconnected)
                return new QaActionResult.Refused("disconnect", "zone session closed");

            if (expectCond is int goal && MeetsQuestGoal(questId, goal, expectItemId))
                return new QaActionResult.Ok($"quest {questId} cond>={goal}");

            if (pages >= maxPages)
                return new QaActionResult.Timeout($"quest dialog exceeded {maxPages} pages");

            if (!_bot.ObservationLog.TryGetNpcHtml(resolvedNpc, out string? html))
                return new QaActionResult.Timeout("npc talk produced no NpcHtml");

            var links = QaNpcHtml.Links(html);
            if (links.Count == 0)
            {
                if (await TryGoalAfterPageAsync() is { } goalOnTerminal)
                    return goalOnTerminal;
                if (expectCond is null)
                    return new QaActionResult.Ok("terminal npc page (no links)");
                string preview = html.Length > 160 ? html[..160] + "…" : html;
                return new QaActionResult.Refused(
                    "no_quest_links",
                    $"npc {npcTemplateId} page has no bypass links (pages={pages}): {preview}");
            }

            if (!TryPickLink(links, questId, linkLabelContains, out var link))
                return new QaActionResult.Refused("missing_quest_link", $"no link matched among {links.Count} anchor(s)");

            if (!followed.Add(link.BypassCommand))
            {
                QaHtmlLink? alt = null;
                foreach (var candidate in links)
                {
                    if (!followed.Contains(candidate.BypassCommand))
                    {
                        alt = candidate;
                        break;
                    }
                }

                if (alt is null)
                {
                    return new QaActionResult.Timeout(
                        $"npc dialog cycle on {link.BypassCommand} (pages={pages})");
                }

                link = alt.Value;
                followed.Add(link.BypassCommand);
            }

            int bypassFrame = _bot.ObservationLog.FrameCount;
            int htmlBeforeBypass = _bot.ObservationLog.NpcHtmlRevision(resolvedNpc);
            Trace.Record("out", nameof(NetOpcode.BypassRequest), link.BypassCommand, DateTimeOffset.UtcNow);
            await _bot.BypassAsync(resolvedNpc, link.BypassCommand, ct);

            var bypassed = await WaitForNpcPageAsync(
                resolvedNpc, bypassFrame, htmlBeforeBypass, questId, expectCond, expectItemId, TimeSpan.FromSeconds(12), ct);
            if (bypassed is QaActionResult.Refused)
                return bypassed;
            if (bypassed is not QaActionResult.Ok)
                return bypassed;
            if (await TryGoalAfterPageAsync() is { } goalAfterBypass)
                return goalAfterBypass;
            if (expectCond is null && linkLabelContains is not null &&
                link.Label.Contains(linkLabelContains, StringComparison.OrdinalIgnoreCase))
                return new QaActionResult.Ok($"clicked link matching '{linkLabelContains}'");
            pages++;
        }

        return expectCond is int target
            ? new QaActionResult.Timeout($"quest {questId} did not reach cond {target}")
            : new QaActionResult.Timeout("npc dialog did not complete");
    }

    bool MeetsQuestGoal(int questId, int expectCond, int? expectItemId)
    {
        if (!_bot.ObservationLog.TryGetQuestCond(questId, out int cond) || cond < expectCond)
            return false;
        if (expectItemId is not int itemId)
            return true;
        var snap = QaWorldProjector.Project(_bot);
        return snap.Inventory.Bag.Any(e => e.ItemId == itemId) ||
               snap.Inventory.Equipped.Any(e => e.ItemId == itemId) ||
               (itemId == 57 && snap.Inventory.Adena > 0);
    }

    static bool TryPickLink(IReadOnlyList<QaHtmlLink> links, int questId, string? labelContains, out QaHtmlLink link)
    {
        if (!string.IsNullOrWhiteSpace(labelContains))
        {
            foreach (var candidate in links)
            {
                if (candidate.Label.Contains(labelContains, StringComparison.OrdinalIgnoreCase))
                {
                    link = candidate;
                    return true;
                }
            }

            link = default;
            return false;
        }

        string questTalk = $"quest_talk:{questId}";
        foreach (var candidate in links)
        {
            if (candidate.BypassCommand.Contains(questTalk, StringComparison.OrdinalIgnoreCase) ||
                candidate.BypassCommand.Contains($"quest_event:{questId}:", StringComparison.OrdinalIgnoreCase) ||
                candidate.BypassCommand.Contains($"Q{questId:D5}", StringComparison.OrdinalIgnoreCase) ||
                candidate.BypassCommand.Contains($"Q00{questId}_", StringComparison.OrdinalIgnoreCase))
            {
                link = candidate;
                return true;
            }
        }

        foreach (var candidate in links)
        {
            if (candidate.Label.Contains("Solidarity", StringComparison.OrdinalIgnoreCase))
            {
                link = candidate;
                return true;
            }
        }

        foreach (var candidate in links)
        {
            if (candidate.BypassCommand.Equals("Script", StringComparison.OrdinalIgnoreCase) ||
                candidate.BypassCommand.StartsWith("Quest", StringComparison.OrdinalIgnoreCase))
            {
                link = candidate;
                return true;
            }
        }

        link = links[0];
        return true;
    }

    bool TryResolveNpc(int templateId, int maxRange, out int objectId, out int distance)
    {
        if (_bot.ObservationLog.TryPickInteractNpc(templateId, maxRange, out objectId, out distance))
            return true;
        return _bot.ObservationLog.TryPickInteractNpc(templateId, GatekeeperTraveler.SightRange, out objectId, out distance);
    }

    async Task<QaActionResult> WaitForNpcPageAsync(
        int npcObjectId,
        int afterFrame,
        int htmlRevisionBefore,
        int questId,
        int? expectCond,
        int? expectItemId,
        TimeSpan budget,
        CancellationToken ct) =>
        await WaitUntilAsync(
            budget,
            ct,
            () =>
            {
                if (_bot.ObservationLog.ContainsRejectAfter(afterFrame, out string? code))
                    return new QaActionResult.Refused(code ?? "reject", "npc dialog rejected");
                if (expectCond is int goal && MeetsQuestGoal(questId, goal, expectItemId))
                    return new QaActionResult.Ok("quest goal reached");
                if (_bot.ObservationLog.NpcHtmlRevision(npcObjectId) > htmlRevisionBefore &&
                    _bot.ObservationLog.TryGetNpcHtml(npcObjectId, out _))
                    return new QaActionResult.Ok("NpcHtml observed");
                return null;
            },
            "no NpcHtml after talk/bypass");

    static string EquippedSignature(QaWorldSnapshot s) =>
        string.Join("|", s.Inventory.Equipped.OrderBy(e => e.EquippedSlot).Select(e => $"{e.EquippedSlot}:{e.ItemId}"));

    void TrackPending(string name, TimeSpan budget, string detail)
    {
        _pending.RemoveAll(p => DateTimeOffset.UtcNow - p.SentAt > p.Budget);
        _pending.Add(new QaPendingCommand(name, DateTimeOffset.UtcNow, budget, detail));
    }

    void DropPending(string name) => _pending.RemoveAll(p => p.Name == name);

    static async Task<QaActionResult> WaitUntilAsync(
        TimeSpan budget,
        CancellationToken ct,
        Func<QaActionResult?> tryComplete,
        string timeoutDetail)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow + budget;
        while (DateTimeOffset.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (tryComplete() is { } done)
                return done;
            await Task.Delay(100, ct);
        }

        return new QaActionResult.Timeout(timeoutDetail);
    }

    static int Distance(int x1, int y1, int x2, int y2)
    {
        long dx = x1 - x2;
        long dy = y1 - y2;
        return (int)Math.Sqrt(dx * dx + dy * dy);
    }
}