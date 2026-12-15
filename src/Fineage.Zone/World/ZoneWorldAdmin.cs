using Fineage.Game;
using Fineage.Game.Economy;
using Fineage.Game.Shops;
using Fineage.Protocol;
using Fineage.Zone.NpcHtml;
using Fineage.Zone.Security;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    const string AdminHtmlRoot = "admin/";
    const string AdminGmShopPage = "admin/gmshops.htm";
    const string AdminSetClassPage = "admin/setclass/human_fighter.htm";

    /// <summary>
    /// Mobius admin bypasses (<c>admin_gmshop</c>, <c>admin_buy</c>, …) — no NPC / range.
    /// Returns null when handled; non-null error string when refused.
    /// </summary>
    string? TryAdminBypass(ZoneSession session, ZoneEntity player, string command)
    {
        string verb = BypassCommands.Token(command);
        string args = ArgsAfter(command, verb);
        AdminRole role = _admin.RoleOf(player.Name);
        if (role == AdminRole.Player)
        {
            AuditAdminDenied(session, verb, AdminAuditTarget(session, args), role, AdminRole.Helper, AdminSourceBypass);
            return "forbidden";
        }

        if (!AdminCommandCatalog.TryGetBypass(verb, out AdminCommandSpec spec))
        {
            ZoneLog.Warn($"admin unknown cmd={verb} object={player.ObjectId}");
            FanGmSystem(session, $"Unknown admin command: {verb}" + AdminTeleportHint(verb));
            AuditAdmin(session, player, verb, AdminAuditTarget(session, args), "", "", AdminSourceBypass,
                "unknown command");
            return "bad_request";
        }

        if (!AdminCommandCatalog.Allows(role, spec.MinimumRole))
        {
            AuditAdminDenied(session, verb, AdminAuditTarget(session, args), role, spec.MinimumRole, AdminSourceBypass);
            return "forbidden";
        }

        string target = AdminAuditTarget(session, args);
        string before = AdminAuditState(session, player, target);
        string? result = DispatchAdminBypass(session, player, verb, args, spec.Family);
        string after = AdminAuditState(session, player, target);
        AuditAdmin(session, player, verb, target, before, after, AdminSourceBypass, result);
        return result;
    }

    string? DispatchAdminBypass(
        ZoneSession session,
        ZoneEntity player,
        string verb,
        string args,
        AdminCommandFamily family)
    {
        if (verb.Equals("admin_gmshop", StringComparison.OrdinalIgnoreCase))
            return SendAdminHtml(session, player, AdminGmShopPage);

        // Mobius AdminAdmin.showMainPage (AdminAdmin.java:281-340): admin_admin[1..7] open the
        // panel pages main/game/effects/server/mods/char/gm _menu.htm; no suffix (admin_admin)
        // and unknown suffixes fall back to main, exactly as Mobius's switch default does.
        if (verb.Equals("admin_admin", StringComparison.OrdinalIgnoreCase)
            || verb.Equals("admin_admin1", StringComparison.OrdinalIgnoreCase)
            || verb.Equals("admin_admin2", StringComparison.OrdinalIgnoreCase)
            || verb.Equals("admin_admin3", StringComparison.OrdinalIgnoreCase)
            || verb.Equals("admin_admin4", StringComparison.OrdinalIgnoreCase)
            || verb.Equals("admin_admin5", StringComparison.OrdinalIgnoreCase)
            || verb.Equals("admin_admin6", StringComparison.OrdinalIgnoreCase)
            || verb.Equals("admin_admin7", StringComparison.OrdinalIgnoreCase))
        {
            int slot = verb.Length > "admin_admin".Length && int.TryParse(verb["admin_admin".Length..], out int parsed)
                ? parsed
                : 0;
            string page = slot switch
            {
                2 => "admin/game_menu.htm",
                3 => "admin/effects_menu.htm",
                4 => "admin/server_menu.htm",
                5 => "admin/mods_menu.htm",
                6 => "admin/char_menu.htm",
                7 => "admin/gm_menu.htm",
                _ => "admin/main_menu.htm"
            };
            return SendAdminHtml(session, player, page);
        }

        // Mobius AdminSuperHaste (AdminSuperHaste.java:76-82): the *_menu verbs open gm_menu.htm.
        if (verb.Equals("admin_superhaste_menu", StringComparison.OrdinalIgnoreCase)
            || verb.Equals("admin_speed_menu", StringComparison.OrdinalIgnoreCase))
            return SendAdminHtml(session, player, "admin/gm_menu.htm");

        if (verb.Equals("admin_html", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(args))
                return SendAdminHtml(session, player, AdminGmShopPage);
            if (!TryNormalizeAdminHtmlPath(args, out string relative))
                return "bad_request";
            return SendAdminHtml(session, player, relative);
        }

        if (verb.Equals("admin_buy", StringComparison.OrdinalIgnoreCase))
        {
            if (!int.TryParse(args.Trim(), out int listId) || listId <= 0)
                return "bad_request";
            return OpenAdminBuyList(session, player, listId);
        }

        if (verb.Equals("admin_create_item", StringComparison.OrdinalIgnoreCase)
            || verb.Equals("admin_give", StringComparison.OrdinalIgnoreCase)
            || verb.Equals("admin_giveitem", StringComparison.OrdinalIgnoreCase))
        {
            if (!TryParseItemCount(args, out int itemId, out int count))
                return "bad_request";
            return TryGiveItem(session, itemId, count);
        }

        if (verb.Equals("admin_setlevel", StringComparison.OrdinalIgnoreCase)
            || verb.Equals("admin_set_level", StringComparison.OrdinalIgnoreCase))
        {
            if (!int.TryParse(args.Trim(), out int level))
                return "bad_request";
            return AdminSetLevel(session, player, level);
        }

        if (verb.Equals("admin_addlevel", StringComparison.OrdinalIgnoreCase)
            || verb.Equals("admin_add_level", StringComparison.OrdinalIgnoreCase))
        {
            if (!int.TryParse(args.Trim(), out int delta))
                return "bad_request";
            return AdminSetLevel(session, player, player.Level + delta);
        }

        if (verb.Equals("admin_setclass", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(args))
                return SendAdminHtml(session, player, AdminSetClassPage);
            if (!int.TryParse(args.Trim(), out int classId) || classId < 0)
                return "bad_request";
            return AdminSetClass(session, player, classId);
        }

        if (verb.Equals("admin_buff", StringComparison.OrdinalIgnoreCase)
            || verb.Equals("admin_buffs", StringComparison.OrdinalIgnoreCase))
        {
            return TryBuffRequest(session, player.ObjectId, effectId: 0, remove: false);
        }

        if (verb.Equals("admin_mbuff", StringComparison.OrdinalIgnoreCase)
            || verb.Equals("admin_magebuff", StringComparison.OrdinalIgnoreCase))
        {
            return AdminApplyBuffSet(session, player, Fineage.Zone.Combat.ZoneBuffs.MageSelfBuffs);
        }

        if (verb.Equals("admin_fbuff", StringComparison.OrdinalIgnoreCase)
            || verb.Equals("admin_fighterbuff", StringComparison.OrdinalIgnoreCase))
        {
            return AdminApplyBuffSet(session, player, Fineage.Zone.Combat.ZoneBuffs.FighterSelfBuffs);
        }

        if (verb.Equals("admin_buff_clear", StringComparison.OrdinalIgnoreCase)
            || verb.Equals("admin_clearbuffs", StringComparison.OrdinalIgnoreCase))
        {
            return TryBuffRequest(session, player.ObjectId, effectId: 0, remove: true);
        }

        if (verb.Equals("admin_spawn", StringComparison.OrdinalIgnoreCase)
            || verb.Equals("admin_spawn_monster", StringComparison.OrdinalIgnoreCase))
        {
            if (!TryParseSpawnArgs(args, out int npcId, out int count))
                return "bad_request";
            return AdminSpawn(session, player, npcId, count);
        }

        if (verb.Equals("admin_kick", StringComparison.OrdinalIgnoreCase))
            return AdminKick(session, player, args);

        return family switch
        {
            AdminCommandFamily.Punishment => TryAdminPunishment(session, player, verb, args),
            AdminCommandFamily.Festival => TryAdminFestival(session, player, verb, args),
            AdminCommandFamily.Teleport => TryAdminTeleport(session, player, verb, args),
            AdminCommandFamily.Combat => TryAdminCombat(session, player, verb, args),
            AdminCommandFamily.Announce => TryAdminAnnounce(session, player, verb, args),
            AdminCommandFamily.Status => TryAdminStatus(session, player, verb, args),
            AdminCommandFamily.Petition => TryAdminPetition(session, player, verb, args),
            AdminCommandFamily.Ride => TryAdminRide(session, player, verb, args),
            _ => UnknownAdminBypass(session, player, verb)
        };
    }

    string? UnknownAdminBypass(ZoneSession session, ZoneEntity player, string verb)
    {
        ZoneLog.Warn($"admin unknown cmd={verb} object={player.ObjectId}");
        FanGmSystem(session, $"Unknown admin command: {verb}" + AdminTeleportHint(verb));
        return "bad_request";
    }

    /// <summary>Mobius has no <c>admin_teleport</c> / <c>admin_tp</c>; point a GM who types one at the real verbs.</summary>
    static string AdminTeleportHint(string verb) =>
        verb.StartsWith("admin_te", StringComparison.OrdinalIgnoreCase) || verb.StartsWith("admin_tp", StringComparison.OrdinalIgnoreCase)
            ? ". Teleport: admin_move_to <x> <y> <z>, admin_teleportto <name>, admin_recall <name>, admin_show_moves, admin_tele"
            : "";

    string? SendAdminHtml(ZoneSession session, ZoneEntity player, string relativePath)
    {
        if (!TryPage(session.Language, relativePath, out string html) || string.IsNullOrEmpty(html))
        {
            ZoneLog.Error($"admin html missing path={relativePath}");
            FanGmSystem(session, $"Admin page {relativePath} is missing from data/html.");
            return "bad_request";
        }

        SendAdminRawHtml(session, player, html, relativePath);
        return null;
    }

    /// <summary>
    /// A GM page has no NPC behind it, so it goes through the same <see cref="NpcHtmlText.Apply"/> with object id 0 and a
    /// fixed speaker, and a token the sender cannot fill is reported with the page file (Npc.java:1034-1038 style).
    /// </summary>
    void SendAdminRawHtml(ZoneSession session, ZoneEntity player, string html, string? source)
    {
        var tokens = new NpcHtmlText.Tokens(0, 0, "GM Shop", player.Name, FestivalMins: null, Source: source);
        string rendered = NpcHtmlText.Apply(html, tokens);
        foreach (string problem in NpcHtmlText.Validate(rendered, tokens))
            ZoneLog.Error(problem);
        FanoutNetHtml(session, 0, 0, rendered, itemId: 0);
    }

    /// <summary>Fulfill an open admin buylist purchase (free rows + paid rows via ShopTrade).</summary>
    string? CompleteAdminBuy(
        ZoneSession session,
        ZoneEntity player,
        Fineage.Game.Shops.BuyListDefinition list,
        ShopLine[] items)
    {
        var free = new List<ShopLine>();
        var paid = new List<ShopLine>();
        foreach (var row in items)
        {
            if (row.ItemId <= 0 || row.Count <= 0)
                return "bad_request";
            var product = list.Find(row.ItemId);
            if (product == null || !_game.Items.TryGet(row.ItemId, out _))
                return "bad_request";
            if (product.Price <= 0)
                free.Add(row);
            else
                paid.Add(row);
        }

        if (paid.Count > 0)
        {
            var inventoryBackup = Fineage.Accounts.CharacterInventory.Rows(player.Inventory!);
            var move = BeginShopMove(LedgerTxKind.ShopBuy, player, npcId: 0, castleId: 0);
            var mutation = Fineage.Game.Shops.ShopTrade.Buy(
                player.Inventory!,
                _game.Items,
                list,
                paid,
                baseTaxPercent: 0,
                castleTaxPercent: 0,
                MaxLoadOf(player),
                Fineage.Game.Shops.ShopTrade.SlotLimit(player.Race),
                _shopStock,
                NowUnixMs());
            if (!mutation.Ok)
            {
                SendDeny(session, mutation);
                return null;
            }

            if (!TryCommitShopMove(move, player, session, mutation, inventoryBackup, []))
                return null;
            SendTouches(session, mutation);
        }

        foreach (var row in free)
        {
            // Mobius admin_buy grants the requested amount as-is. TryGiveItem caps at
            // MaxGrantCount (10 000) to keep a single chat verb from minting unbounded items,
            // but that cap would silently refuse "10 000 000 Gold Bar" on the GM currency page.
            // Grant free GM rows in chunks so the whole requested amount lands in one purchase.
            string? err = TryGiveAdminFreeItem(session, row.ItemId, row.Count);
            if (err != null)
                return err;
        }

        SendComplete(session);
        FanNetBuy(session, AdminBuyListMsg(list), AdminBalance(player));
        SaveInventory(session, player.Inventory!);
        return null;
    }

    string? OpenAdminBuyList(ZoneSession session, ZoneEntity player, int listId)
    {
        if (!_buyLists.TryGet(listId, out var list))
        {
            ZoneLog.Info($"admin buy missing list={listId}");
            return "bad_request";
        }

        // Mobius AdminShop: BuyList(buyList, adena, 0) — no NPC tax, empty npc allow-list OK.
        player.Shop = new Fineage.Zone.Shops.ShopSession
        {
            NpcObjectId = 0,
            BuyListId = listId,
            IsAdmin = true,
            SellOpen = false
        };
        var buy = AdminBuyListMsg(list);
        var balance = AdminBalance(player);
        FanNetBuy(session, buy, balance);
        ZoneLog.Info($"admin buy object={player.ObjectId} list={listId}");
        return null;
    }

}
