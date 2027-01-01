using Fineage.Game.Economy;
using Fineage.Game.Quests;
using Fineage.Net.Contract;

namespace Fineage.Zone.World;

/// <summary>
/// Mobius CT0 newbie tutorial driver. The steps are datapack rows (Q255 Tutorial, Q999 T0Tutorial, NewbieHelper, all
/// hidden script states); this file only routes what Mobius routes into <c>Q00255_Tutorial.notifyEvent</c> — enter
/// world, death, low HP, level-up, item pickup, the four RequestTutorial* packets and quest timers — and sends the
/// client effects a step produced (TutorialShowHtml / CloseHtml / ShowQuestionMark / EnableClientEvent, tutorial
/// voices, the radar marker).
/// </summary>
public sealed partial class ZoneWorld
{
    /// <summary>Mobius <c>startQuestTimer</c>: one pending quest event for one live session.</summary>
    sealed record PendingQuestTimer(ZoneSession Session, int QuestId, string Name, long DueUnixMs);

    readonly Dictionary<int, List<PendingQuestTimer>> _questTimers = [];

    /// <summary>
    /// A CE45 test that landed outside a step: the HP write happened on a thread that may not read the world, so the
    /// tutorial script waits for the next step instead of running there. Keyed by object id, the logon order is the
    /// order the writes happened.
    /// </summary>
    readonly SortedSet<int> _pendingLowHpChecks = [];

    /// <summary>
    /// Mobius <c>player.getQuestState("Q00255_Tutorial")</c> → <c>notifyEvent(evt, null, player)</c>. Nothing happens when the
    /// character has no tutorial state (created before the tutorial existed, like a Mobius character without the row).
    /// </summary>
    void NotifyTutorial(ZoneEntity player, string rawEvent)
    {
        if (player.Kind != ZoneEntityKind.Player || player.Session == null || player.Inventory == null)
            return;
        if (player.Quests.Find(TutorialScript.QuestId) == null)
            return;
        string? evt = TutorialScript.Event(rawEvent, out string? error);
        if (evt == null)
        {
            if (error != null)
                ZoneLog.Error($"[tutorial] object={player.ObjectId} {error}");
            return;
        }

        RunScriptEvent(player, TutorialScript.QuestId, evt);
    }

    /// <summary>One no-NPC quest event (Mobius <c>notifyEvent(evt, null, player)</c>): Q255 tutorial events and quest timers.</summary>
    void RunScriptEvent(ZoneEntity player, int questId, string evt)
    {
        if (player.Session is not { } session || player.Inventory == null)
            return;
        var outcome = RecordQuest(player, () => _quests.ScriptEvent(player.Quests, player.Inventory, questId, evt, QuestActorOf(player)));
        // No step for this event in this state: the Mobius script falls through every branch and does nothing.
        if (!outcome.Ok)
            return;
        Publish(session, player, outcome, npcObjectId: 0, npcId: 0);
    }

    /// <summary>The client effects of one step, in script order (Mobius sends each the moment the script calls it).</summary>
    void ApplyQuestClientFx(ZoneSession session, ZoneEntity player, IReadOnlyList<QuestOp> fx)
    {
        if (NetBridge == null || fx.Count == 0)
            return;
        int[] self = [session.ObjectId];
        foreach (var op in fx)
        {
            switch (op)
            {
                case TutorialUiOp tutorial:
                    NetBridge.FanoutTutorialUi(self, new TutorialUiNetMsg
                    {
                        Kind = (TutorialUiKind)tutorial.Kind,
                        Html = tutorial.Kind == TutorialUiWireKind.ShowHtml
                            ? _pages.Document(session.Language, tutorial.HtmlKey, tutorial.Html)
                            : "",
                        EventId = tutorial.Id,
                        // Legacy byte of the Fineage TutorialUi frame; Interlude has no such field. Always 1 until the
                        // client contract drops it (#1203 client part).
                        On = true
                    });
                    break;
                case VoiceOp voice:
                    // Mobius QuestState.playTutorialVoice: PlaySound(2, voice, 0, 0, x, y, z) to the player only.
                    NetBridge.FanoutPlaySound(self, 2, voice.Name, 0, player.X, player.Y, player.Z, 0);
                    break;
                case RadarOp radar:
                    AddRadarMarker(player, radar.X, radar.Y, radar.Z);
                    break;
                case RemoveRadarOp remove:
                    RemoveRadarMarker(player, remove.X, remove.Y, remove.Z);
                    break;
            }
        }
    }

    /// <summary>
    /// Mobius <c>Radar.addMarker(x, y, z)</c> (quest <c>addRadar</c>, RaidbossInfo, NpcLocationInfo): RadarControl clears the
    /// previous marker and shows this one. Fineage sends it as one <c>QuestDirection</c> frame (quest 0, show) that the
    /// client applies as "replace the radar target".
    /// </summary>
    void AddRadarMarker(ZoneEntity player, int x, int y, int z) =>
        SendQuestDirection(player, QuestDirectionWire.MobiusShowRadarAdd, x, y, z);

    /// <summary>Mobius <c>Radar.removeMarker(x, y, z)</c> (quest <c>removeRadar</c>): RadarControl delete at that point only.</summary>
    void RemoveRadarMarker(ZoneEntity player, int x, int y, int z) =>
        SendQuestDirection(player, QuestDirectionWire.MobiusShowRadarDelete, x, y, z);

    void SendQuestDirection(ZoneEntity player, int mobiusShowRadar, int x, int y, int z) =>
        NetBridge?.FanoutQuestDirection([player.ObjectId],
            QuestDirectionWire.FromMobiusRadarControl(mobiusShowRadar, questId: 0, x, y, z));

    /// <summary>
    /// Mobius <c>PlayerStatus.setCurrentHp</c>: after any HP change, at or under 30% of max HP the Q255 tutorial hears
    /// <c>CE45</c> (<c>PlayerStatus.java:314-327</c>). Subscribed to <see cref="ZoneEntity.HpChanged"/> once per live
    /// player, so damage, drain, lethal, regen and max-HP changes all pass through this one test.
    /// </summary>
    void OnPlayerHpChanged(ZoneEntity player)
    {
        if (player.Dead || player.MaxHp <= 0)
            return;
        if (player.CurHp > player.MaxHp * 0.3)
            return;
        // The setter runs on whoever wrote the HP: a world stage, a command, a region body on a worker thread, or a
        // handler/flush thread outside any of those. Only the first three may run the quest script, which reads region
        // ownership and rolls from the owning region's stream; off-step the test is repeated by the next step, which is
        // where Mobius' setCurrentHp caller would have been anyway.
        if (!MayRunQuestScript)
        {
            _pendingLowHpChecks.Add(player.ObjectId);
            return;
        }
        RunLowHpCheck(player);
    }

    /// <summary>
    /// Whether this thread may run a quest script: the world's step (world stages, commands), a region body, or a
    /// world nobody drives (tests and tools), where every thread may touch it.
    /// </summary>
    bool MayRunQuestScript => _affinity.MayTouch || RegionBodyScope.Of(this) != null;

    /// <summary>The CE45 step for one player; callers already established that HP is at or under 30%.</summary>
    void RunLowHpCheck(ZoneEntity player)
    {
        // Reentrancy guard: a CE45 step may itself move HP, and the setter runs this handler synchronously. Mobius
        // nests the same way (setCurrentHp → notifyEvent → any HP write → setCurrentHp), but a guard keeps one
        // assignment from recursing through the script engine; the next real HP write re-checks anyway.
        if (_inHpHook)
            return;
        try
        {
            _inHpHook = true;
            if (player.CurHp <= player.MaxHp * 0.3)
                NotifyTutorial(player, TutorialScript.LowHp);
        }
        finally
        {
            _inHpHook = false;
        }
    }

    /// <summary>
    /// Runs the CE45 tests deferred by HP writes made off the simulation thread. A player that left the world, or whose
    /// bar recovered before the step, needs nothing.
    /// </summary>
    void TickDeferredLowHpChecks()
    {
        if (_pendingLowHpChecks.Count == 0)
            return;
        int[] due = [.. _pendingLowHpChecks];
        _pendingLowHpChecks.Clear();
        foreach (int objectId in due)
        {
            if (_byId.TryGetValue(objectId, out var player) && player.Session != null)
                RunLowHpCheck(player);
        }
    }

    bool _inHpHook;

    /// <summary>Mobius <c>startQuestTimer</c> / <c>cancelQuestTimers</c> of one step, for this player.</summary>
    void ApplyQuestTimers(ZoneSession session, IReadOnlyList<QuestTimerChange> timers)
    {
        if (timers.Count == 0)
            return;
        long now = NowUnixMs();
        if (!_questTimers.TryGetValue(session.ObjectId, out var pending))
            _questTimers[session.ObjectId] = pending = [];
        foreach (var (questId, op) in timers)
        {
            switch (op)
            {
                case CancelTimerOp cancel:
                    // DELIBERATE DIVERGENCE, decision pending. Mobius cancelQuestTimers(String name) (Quest.java:308-330)
                    // clears that name for every player, since Quest._questTimers is keyed by name alone. Q255 cancels
                    // "QT" on the Ex -2 → -3 step (Q00255_Tutorial.java:237), so under Mobius a second newbie whose QT is
                    // armed has it cancelled by the first one's step and never receives the welcome page (stuck at
                    // Ex -2). Keeping the cancel scoped to the acting player avoids that; the deviation is pinned by
                    // Two_players_in_Q255_at_once_do_not_cancel_each_others_quest_timer and raised in the PR.
                    pending.RemoveAll(t => t.QuestId == questId && t.Name == cancel.Name);
                    break;
                case StartTimerOp start:
                    if (pending.Exists(t => t.QuestId == questId && t.Name == start.Name && t.Session == session))
                        break;
                    pending.Add(new PendingQuestTimer(session, questId, start.Name, now + start.DelayMs));
                    break;
            }
        }
    }

    void TickQuestTimers(long now)
    {
        if (_questTimers.Count == 0)
            return;
        List<PendingQuestTimer>? due = null;
        List<int>? empty = null;
        foreach (var (objectId, pending) in _questTimers)
        {
            for (int i = pending.Count - 1; i >= 0; i--)
            {
                var timer = pending[i];
                bool live = _byId.TryGetValue(objectId, out var who) && who.Session == timer.Session;
                if (live && timer.DueUnixMs > now)
                    continue;
                pending.RemoveAt(i);
                // A timer of a session that left dies with it (Mobius cancels quest timers on logout).
                if (live)
                    (due ??= []).Add(timer);
            }

            if (pending.Count == 0)
                (empty ??= []).Add(objectId);
        }

        foreach (int id in empty ?? [])
            _questTimers.Remove(id);
        if (due == null)
            return;
        due.Sort(static (a, b) => a.DueUnixMs.CompareTo(b.DueUnixMs));
        foreach (var timer in due)
        {
            if (_byId.TryGetValue(timer.Session.ObjectId, out var player) && player.Session == timer.Session)
                WithDeferredInventoryPersist(() => { RunScriptEvent(player, timer.QuestId, timer.Name); return 0; });
        }
    }

    internal void AdvanceQuestTimers(long now)
    {
        using (_affinity.Step())
            TickQuestTimers(now);
    }

    /// <summary>Mobius <c>Npc.dropItem(player, itemId, count)</c> from a quest kill step: a protected ground stack at the NPC.</summary>
    void ApplyQuestNpcDrops(ZoneEntity player, ZoneEntity npc, IReadOnlyList<NpcDropOp> drops)
    {
        foreach (var drop in drops)
        {
            var template = _game.Items.Require(drop.ItemId);
            var rng = Rng(_dropRandom, npc);
            int dx = rng.Next(DeathDropScatter * 2 + 1) - DeathDropScatter;
            int dy = rng.Next(DeathDropScatter * 2 + 1) - DeathDropScatter;
            int groundId = _itemIds.Next();
            var move = BeginLedgerMove(LedgerTxKind.Loot, player.ObjectId, npc.NpcId);
            PostOntoGroundPlanned(move, LedgerAccount.Of(SystemAccount.DropSource), groundId, drop.ItemId, drop.Count,
                template.Stackable ? [] : [groundId]);
            if (move.CheckCommit() != LedgerRejection.None)
            {
                ZoneLog.Error($"[quest] npc_drop item={drop.ItemId} npc={npc.NpcId} for object={player.ObjectId}: ledger rejected the ground posting");
                continue;
            }

            SpawnGroundStack(drop.ItemId, drop.Count, npc.X + dx, npc.Y + dy, npc.Z, npc.InstanceId, WatchingPlayers(npc.ObjectId),
                npc.ObjectId, ownerObjectId: player.ObjectId, expireAtMs: NowUnixMs() + GroundItemAutoDestroyMs,
                reserveObjectId: groundId);
            move.Commit(LedgerHoldingsOf);
        }
    }

    /// <summary>
    /// The Mobius RequestTutorial* packets: <c>RequestTutorialLinkHtml</c> (<c>close</c> sends TutorialCloseHtml, then the link
    /// is the tutorial's event), <c>RequestTutorialPassCmdToServer</c> (the command is the event),
    /// <c>RequestTutorialQuestionMark</c> (<c>QM</c>+number) and <c>RequestTutorialClientEvent</c> (<c>CE</c>+event id).
    /// Mobius first offers link and command text to the admin/voiced bypass handlers; no Interlude tutorial page links one.
    /// </summary>
    public Task<string?> TryTutorialRequestAsync(ZoneSession session, ushort opcode, string? text, int number, CancellationToken ct) =>
        opcode switch
        {
            NetOpcode.RequestTutorialLinkHtml => TutorialRequest(session, text, closeLink: true),
            NetOpcode.RequestTutorialPassCmdToServer => TutorialRequest(session, text, closeLink: false),
            NetOpcode.RequestTutorialQuestionMark => TutorialRequest(session, TutorialScript.QuestionMark(number), closeLink: false),
            NetOpcode.RequestTutorialClientEvent => TutorialRequest(session, TutorialScript.ClientEvent(number), closeLink: false),
            _ => throw new ArgumentOutOfRangeException(nameof(opcode), opcode, "not a RequestTutorial* opcode")
        };

    Task<string?> TutorialRequest(ZoneSession session, string? evt, bool closeLink)
    {
        if (!IsLive(session))
            return Task.FromResult<string?>("world");
        if (string.IsNullOrEmpty(evt) || evt.Length > 64)
            return Task.FromResult<string?>("bad_request");
        return Task.FromResult(WithDeferredInventoryPersist<string?>(() =>
        {
            if (!TryPlayer(session, out var player))
                return "world";
            if (closeLink && evt.Equals("close", StringComparison.OrdinalIgnoreCase))
                NetBridge?.FanoutTutorialUi([session.ObjectId], new TutorialUiNetMsg { Kind = TutorialUiKind.CloseHtml, On = true });
            NotifyTutorial(player, evt);
            return null;
        }));
    }
}
