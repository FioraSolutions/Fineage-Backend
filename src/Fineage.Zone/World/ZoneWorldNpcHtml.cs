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
            {
                NetBridge?.FanoutNpcHtml([session.ObjectId], new NpcHtmlMsg
                {
                    NpcObjectId = 0,
                    NpcId = 0,
                    Html = npcLessReply.Html,
                    ItemId = npcLessReply.ItemId
                });
            }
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
        // Mobius RequestBypassToServer: validateHtmlAction chains the origin object, then the npc_ branch is
        // isInsideRadius2D(object, Npc.INTERACTION_DISTANCE) — a flat circle, not the 3D sphere Npc.canInteract uses.
        // That is why a gatekeeper on a platform answers talk (3D) but refuses every link when the pawn stands below it.
        // The radius is Npc.INTERACTION_DISTANCE = 250 (Npc.java:110).
        if (!InInteractGate(player, npc, InteractGate.Circle2D))
            return "range";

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
    void FanoutNetHtml(ZoneSession session, ZoneEntity npc, string html)
    {
        if (NetBridge == null || session.ObjectId <= 0)
            return;
        if (html != null && html.Contains(NpcHtmlText.ObjectIdToken, StringComparison.Ordinal))
            ZoneLog.Error($"[npc-html] unexpanded {NpcHtmlText.ObjectIdToken} in page for npc objectId={npc.ObjectId} npcId={npc.NpcId}; page bypassed SendHtml");
        NetBridge.FanoutNpcHtml([session.ObjectId], new NpcHtmlMsg
        {
            NpcObjectId = npc.ObjectId,
            NpcId = npc.NpcId,
            Html = html ?? "",
            ItemId = 0
        });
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
