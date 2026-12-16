using Fineage.Protocol;
using Fineage.Zone.NpcHtml;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    public Task<string?> TryBypassAsync(ZoneSession session, int npcObjectId, string? command, CancellationToken ct)
    {
        if (!IsLive(session))
            return Task.FromResult<string?>("world");

        // Bypass may class-change / fee / warehouse → SaveInventory after the change (B8).
        return Task.FromResult(WithDeferredInventoryPersist(() => Bypass(session, npcObjectId, command)));
    }

    string? Bypass(ZoneSession session, int npcObjectId, string? command)
    {
        if (!TryPlayer(session, out var player))
            return "world";

        // Mobius admin_* (gmshop / buy / setlevel): no NPC required; KuK + FINEAGE_ZONE_ADMIN.
        if (TryNormalizeAdminCommand(command, out string adminCmd))
            return TryAdminBypass(session, player, adminCmd);

        // Mobius RequestBypassToServer: community board commands skip NPC / HTML-action validation.
        if (!string.IsNullOrWhiteSpace(command) && CommunityBoard.IsBoardCommand(command))
            return TryCommunityBoardBypass(session, player, command.Trim());

        // Mobius RequestBypassToServer.java:93-115 (pinned e4b90cdf): outside the _possibleNonHtmlCommands
        // exemptions below, a bypass only runs when Player.validateHtmlAction finds the command in the HTML
        // this session was last shown — -1 drops it; a positive origin also gets the NPC range check here.
        // The origin comes from the session cache, never from the client's NpcObjectId (that field only
        // says which window the click came from).
        int htmlOrigin = -1;
        if (!IsPossibleNonHtmlCommand(command))
        {
            string? shown = NormalizeShownCommand(command);
            htmlOrigin = shown == null ? -1 : session.HtmlActions.Validate(shown);
            if (htmlOrigin < 0)
            {
                ZoneLog.Error($"[html-action] bypass '{command}' refused for {player.Name}: not in the last HTML shown to this session");
                return NpcHtmlProtocol.HtmlAction;
            }
        }

        // Mobius RequestBypassToServer: HTML shown with no NPC (the help book) validates with origin 0 and its
        // handler runs with a null target. The registry answers from the handler's own RequiresNpc declaration —
        // no second token list; everything else still goes through the NPC-bound split below (#1238).
        if (npcObjectId <= 0 && BypassCommands.TrySplitNpcLess(command, out string npcLessCommand) &&
            _bypasses.FindNpcLess(npcLessCommand) is { } npcLessHandler)
        {
            if (player.Dead)
                return InventoryProtocol.Dead;
            var npcLessReply = npcLessHandler.Handle(new BypassCall
            {
                NpcObjectId = 0,
                NpcId = 0,
                NpcName = "",
                NpcType = "",
                PlayerName = player.Name,
                Command = npcLessCommand,
                Language = session.Language
            });
            if (npcLessReply.Error != null)
                return npcLessReply.Error;
            if (npcLessReply.Html != null)
                FanoutNetHtml(session, 0, 0, npcLessReply.Html, npcLessReply.ItemId);
            return null;
        }

        if (!BypassCommands.TrySplit(npcObjectId, command, out int resolvedId, out var verb))
            return "bad_request";
        if (!_byId.TryGetValue(resolvedId, out var npc) || npc.Kind != ZoneEntityKind.Npc)
            return QuestProtocol.Npc;
        if (npc.Attackable)
            return NpcHtmlProtocol.Attackable;
        if (player.Dead)
            return InventoryProtocol.Dead;
        // Mobius: the originating NPC must still be in interaction range when the link is clicked
        // (RequestBypassToServer.java:107-112, Npc.INTERACTION_DISTANCE = 250, 2D —
        // isInsideRadius2D, not the 3D sphere Npc.canInteract uses: a gatekeeper on a platform answers
        // talk (3D) but refuses every link when the pawn stands below it). Checked against the origin the
        // cache recorded for the page, not the id the client claims now.
        if (htmlOrigin > 0)
        {
            if (!_byId.TryGetValue(htmlOrigin, out var originNpc) || originNpc.Kind != ZoneEntityKind.Npc)
                return QuestProtocol.Npc;
            if (!InInteractGate(player, originNpc, InteractGate.Circle2D))
                return "range";
        }

        if (string.Equals(verb, "DepositC", StringComparison.Ordinal) || string.Equals(verb, "WithdrawC", StringComparison.Ordinal))
            return OpenClanWarehouse(session, player, npc, deposit: verb == "DepositC");
        if (TryClanMasterVerb(session, player, npc, verb, out var clanError))
            return clanError;

        IBypassHandler? handler = string.Equals(npc.NpcType, "ClanHallManager", StringComparison.Ordinal) &&
                                 ClanHallManagerBypassHandler.IsHallOnlyCommand(verb)
            ? new ClanHallManagerBypassHandler()
            : _bypasses.Find(verb);
        if (handler == null)
        {
            SendHtml(session, player, npc, BypassRegistry.NotImplemented);
            return null;
        }

        var reply = handler.Handle(new BypassCall
        {
            NpcObjectId = npc.ObjectId,
            NpcId = npc.NpcId,
            NpcName = npc.Name,
            NpcType = npc.NpcType,
            PlayerName = player.Name,
            Command = verb,
            Language = session.Language
        });
        if (reply.Error != null)
            return reply.Error;
        if (reply.ReplayTalk)
            return Talk(session, npc.ObjectId, questId: 0, eventName: null, out _);
        if (reply.ShowQuestList)
        {
            SendQuestList(session, player, npc);
            return null;
        }

        if (reply.ScriptName != null)
            return NpcScriptBypass(session, player, npc, reply.ScriptName, reply.ScriptEvent);

        if (reply.QuestAction)
        {
            if (reply.QuestId <= 0 || reply.QuestEvent.Length > 64 || !EventOk(reply.QuestEvent))
                return "bad_request";
            return Talk(session, npc.ObjectId, reply.QuestId, reply.QuestEvent, out _);
        }

        if (reply.BuyListId is int buyListId)
            return OpenBuyList(session, player, npc, buyListId);
        if (reply.WearListId is int wearListId)
            return OpenWearList(session, player, npc, wearListId);
        if (reply.OpenSell)
            return OpenSellList(session, player, npc);
        if (reply.MultiSellListId is int multiListId)
            return OpenMultiSell(session, player, npc, multiListId, reply.MultiSellInventoryOnly);
        if (reply.Service != null)
            return ApplyNpcService(session, player, npc, reply);

        SendHtml(session, player, npc, reply.Html ?? NpcHtmlText.NothingToSay);
        return null;
    }

    void SendNpcPage(ZoneSession session, ZoneEntity player, ZoneEntity npc, int page)
    {
        if (page == 0 && OlympiadFirstPage(player, npc, out var olympiad, out string? olympiadSource))
        {
            SendHtml(session, player, npc, olympiad!, olympiadSource);
            return;
        }
        if (page == 0 && MammonFirstPage(session, player, npc, out var mammon, out string? mammonSource))
        {
            if (mammon != null)
                SendHtml(session, player, npc, mammon, mammonSource);
            return;
        }
        if (page == 0 && FestivalFirstPage(session, player, npc, out var festival, out string? festivalSource))
        {
            if (festival != null)
                SendHtml(session, player, npc, festival, festivalSource);
            return;
        }
        if (page == 0 && RaidBossRankingFirstPage(player, npc, out var raidRanking))
        {
            SendHtml(session, player, npc, raidRanking!);
            return;
        }
        // Mobius ai/others/HealerTrainer.onFirstTalk: the healer trainers answer from the script folder
        // (imported into trainer/{id}.htm), not from Trainer.getHtmlPath. Same first-talk seam as the others.
        if (page == 0 && NpcScripts.TryScriptForNpc(npc.NpcId, out var script) &&
            script.Pipeline.Equals("healer_trainer", StringComparison.Ordinal))
        {
            HealerTrainerBypass(session, player, npc, "");
            return;
        }
        SendHtml(session, player, npc, _pages.ReadNpcPage(session.Language, npc.NpcType, npc.NpcId, page, out string pageSource), pageSource);
    }

    void SendQuestList(ZoneSession session, ZoneEntity player, ZoneEntity npc)
    {
        string html = _quests.QuestChoiceHtml(player.Quests, npc.NpcId, npc.Name, QuestActorOf(player));
        // Net client shows quest choice as the same HTML window.
        SendHtml(session, player, npc, html);
    }

    void SendHtml(ZoneSession session, ZoneEntity player, ZoneEntity npc, string html) =>
        SendHtml(session, player, npc, html, source: null);

    /// <summary>
    /// The one sender for NPC dialog html. Every page token — <c>%objectId%</c>, <c>%npcId%</c>,
    /// <c>%npcname%</c>/<c>%npc_name%</c>, <c>%playername%</c>, <c>%festivalMins%</c> — is expanded here and only here,
    /// which is where Mobius does it too: <c>Npc.showChatWindow</c> after <c>setFile</c> (Npc.java:1034-1038),
    /// <c>DimensionalRiftManager.showHtmlFile</c> (DimensionalRiftManager.java:430-434). A page builder fills its own
    /// table tokens and hands the template over; it never expands a sender token.
    /// <paramref name="source"/> is the relative <c>data/html</c> path the template came from, so a token the sender
    /// cannot fill is logged with the page file next to the NPC ids.
    /// </summary>
    void SendHtml(ZoneSession session, ZoneEntity player, ZoneEntity npc, string html, string? source)
    {
        string npcName = _pages.Name(session.Language, "npc", npc.NpcId, npc.Name);
        // Mobius computes the seven-signs line in the sender (Npc.java:1038) and only pages that carry the token need it.
        string? festivalMins = html != null && html.Contains(NpcHtmlText.FestivalMinsToken, StringComparison.Ordinal)
            ? FestivalMinsLine()
            : null;
        var tokens = new NpcHtmlText.Tokens(npc.ObjectId, npc.NpcId, npcName, player.Name, festivalMins, source);
        string rendered = NpcHtmlText.Apply(html, tokens);
        foreach (string problem in NpcHtmlText.Validate(rendered, tokens))
            ZoneLog.Error(problem);
        FanoutNetHtml(session, npc, rendered);
    }

    /// <summary>
    /// The one exit for NPC dialog html. Mobius substitutes <c>%objectId%</c> before the packet leaves
    /// (<c>Npc.insertObjectIdAndShowChatWindow</c>, Npc.java:735), so every NPC page — talk, bypass reply,
    /// quest list, quest dialog — must arrive here already rendered by <see cref="SendHtml"/>.
    /// </summary>
    void FanoutNetHtml(ZoneSession session, ZoneEntity npc, string html) =>
        FanoutNetHtml(session, npc.ObjectId, npc.NpcId, html, itemId: 0);

    /// <summary>
    /// The one exit for every HTML page that leaves the world (Mobius: every AbstractHtmlPacket.run
    /// records the page's actions into the player's cache before the packet is written). The scope's
    /// cache is cleared and rebuilt from the page being sent, with this page's origin — so a link from
    /// an older page of the same scope no longer validates (AbstractHtmlPacket.java:133-149,
    /// Util.buildHtmlActionCache Util.java:547). ItemId != 0 is the NPC_ITEM_HTML scope
    /// (NpcHtmlMessage.java:85), anything else NPC_HTML.
    /// </summary>
    void FanoutNetHtml(ZoneSession session, int npcObjectId, int npcId, string? html, int itemId)
    {
        string page = html ?? "";
        if (page.Contains(NpcHtmlText.ObjectIdToken, StringComparison.Ordinal))
            ZoneLog.Error($"[npc-html] unexpanded {NpcHtmlText.ObjectIdToken} in page for npc objectId={npcObjectId} npcId={npcId}; page bypassed SendHtml");
        var scope = itemId != 0 ? HtmlActionScope.NpcItemHtml : HtmlActionScope.NpcHtml;
        session.HtmlActions.Clear(scope);
        session.HtmlActions.RecordPage(scope, npcObjectId, page);
        if (NetBridge == null || session.ObjectId <= 0)
            return;
        NetBridge.FanoutNpcHtml([session.ObjectId], new NpcHtmlMsg
        {
            NpcObjectId = npcObjectId,
            NpcId = npcId,
            Html = page,
            ItemId = itemId
        });
    }

    /// <summary>
    /// Mobius <c>_possibleNonHtmlCommands</c> (RequestBypassToServer.java:56-66, pinned e4b90cdf):
    /// <c>_bbs</c>, <c>bbs</c>, <c>_mail</c>, <c>_friend</c>, <c>_match</c>, <c>_diary</c>,
    /// <c>OlympiadArenaChange</c>, <c>manor_menu_select</c> skip HTML-action validation (prefix match,
    /// exactly as Mobius: RequestBypassToServer.java:94-102). No additions — an exempt prefix with no
    /// handler still ends in the dispatch below's refusals.
    /// </summary>
    static bool IsPossibleNonHtmlCommand(string? command)
    {
        if (string.IsNullOrWhiteSpace(command))
            return false;
        string text = command.Trim();
        if (text.StartsWith("bypass -h ", StringComparison.OrdinalIgnoreCase))
            text = text["bypass -h ".Length..].TrimStart();
        else if (text.StartsWith("bypass ", StringComparison.OrdinalIgnoreCase))
            text = text["bypass ".Length..].TrimStart();
        return text.StartsWith("_bbs", StringComparison.Ordinal)
            || text.StartsWith("bbs", StringComparison.Ordinal)
            || text.StartsWith("_mail", StringComparison.Ordinal)
            || text.StartsWith("_friend", StringComparison.Ordinal)
            || text.StartsWith("_match", StringComparison.Ordinal)
            || text.StartsWith("_diary", StringComparison.Ordinal)
            || text.StartsWith("OlympiadArenaChange", StringComparison.Ordinal)
            || text.StartsWith("manor_menu_select", StringComparison.Ordinal);
    }

    /// <summary>
    /// The string Mobius compares against the cache: the raw command minus the <c>bypass -h </c> /
    /// <c>bypass </c> prefix the client puts in front of a link (the cache stores the target without it,
    /// Util.buildHtmlBypassCache Util.java:484). Null when there is nothing to compare.
    /// </summary>
    static string? NormalizeShownCommand(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;
        string text = raw.Trim();
        if (text.StartsWith("bypass -h ", StringComparison.OrdinalIgnoreCase))
            text = text["bypass -h ".Length..].TrimStart();
        else if (text.StartsWith("bypass ", StringComparison.OrdinalIgnoreCase))
            text = text["bypass ".Length..].TrimStart();
        return text.Length == 0 ? null : text;
    }

    static bool TryNormalizeAdminCommand(string? raw, out string command)
    {
        command = "";
        if (string.IsNullOrWhiteSpace(raw))
            return false;

        var text = raw.Trim();
        if (text.StartsWith("bypass -h ", StringComparison.OrdinalIgnoreCase))
            text = text["bypass -h ".Length..].TrimStart();
        else if (text.StartsWith("bypass ", StringComparison.OrdinalIgnoreCase))
            text = text["bypass ".Length..].TrimStart();

        // npc_<id>_admin_buy 9917 from HTML when a fake npc id was baked in — still admin.
        if (text.StartsWith("npc_", StringComparison.OrdinalIgnoreCase))
        {
            int split = text.IndexOf('_', 4);
            if (split > 4)
                text = text[(split + 1)..].TrimStart();
        }

        if (!text.StartsWith("admin_", StringComparison.OrdinalIgnoreCase))
            return false;
        if (text.Length > BypassCommands.MaxLength)
            return false;
        command = text;
        return true;
    }
}
