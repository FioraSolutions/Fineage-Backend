using Fineage.Accounts;
using Fineage.Game.Economy;
using Fineage.Game.Shops;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Bosses;
using Fineage.Zone.NpcScripts;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    NpcScriptAreaCatalog? _npcScriptAreas;
    readonly HashSet<int> _valakasHallAllowed = [];
    int _valakasLairPlayerCount;
    int _frintezzaLocCycle = 1;
    int _frintezzaInsideCount;

    NpcScriptAreaCatalog NpcScriptAreas => _npcScriptAreas ??= NpcScriptAreaCatalog.LoadDefault();

    string? ToIVortexBypass(ZoneSession session, ZoneEntity player, ZoneEntity npc, string scriptEvent)
    {
        var rules = NpcScriptAreas.ToIVortex;
        if (!rules.NpcIds.Contains(npc.NpcId))
            return FinishUnhandledScriptPage(session, player, npc, "ToIVortex", scriptEvent, "wrong npc");

        string evt = (scriptEvent ?? "").Trim();
        if (int.TryParse(evt, out int floor) && rules.Floors.TryGetValue(floor, out var loc))
        {
            var inventory = player.Inventory;
            if (inventory == null || inventory.CountOf(loc.StoneItemId) < 1)
                return SendNpcScriptFolderPage(session, player, npc, "toi_vortex", "no-stones.htm");

            if (!NpcScriptConsumeItem(session, player, loc.StoneItemId, 1, LedgerTxKind.QuestReward))
                return null;
            Relocate(player, loc.X, loc.Y, loc.Z);
            return null;
        }

        if (rules.Stones.TryGetValue(evt, out int stoneItemId))
        {
            var inventory = player.Inventory;
            if (inventory == null || inventory.CountOf(ShopTrade.AdenaItemId) < rules.TradeAdena)
                return SendNpcScriptFolderPage(session, player, npc, "default", $"{npc.NpcId}no-adena.htm");

            if (!NpcScriptConsumeAdena(session, player, rules.TradeAdena))
                return null;
            if (!NpcScriptGiveItem(session, player, stoneItemId, 1))
                return null;
            return null;
        }

        return FinishUnhandledScriptPage(session, player, npc, "ToIVortex", evt, "unknown event");
    }

    string? EchoCrystalsBypass(ZoneSession session, ZoneEntity player, ZoneEntity npc, string scriptEvent)
    {
        var rules = NpcScriptAreas.EchoCrystals;
        if (!rules.NpcIds.Contains(npc.NpcId))
            return FinishUnhandledScriptPage(session, player, npc, "EchoCrystals", scriptEvent, "wrong npc");

        string evt = (scriptEvent ?? "").Trim();
        if (evt.Length == 0)
            return SendNpcScriptFolderPage(session, player, npc, "echo_crystals", "1.htm");

        if (!int.TryParse(evt, out int scoreId) || !rules.Scores.TryGetValue(scoreId, out var recipe))
            return FinishUnhandledScriptPage(session, player, npc, "EchoCrystals", evt, "unknown score");

        var inventory = player.Inventory;
        if (inventory == null || inventory.CountOf(scoreId) < 1)
            return SendNpcScriptFolderPage(session, player, npc, "default", $"{npc.NpcId}-{recipe.NoScorePage}.htm");
        if (inventory.CountOf(ShopTrade.AdenaItemId) < rules.CostAdena)
            return SendNpcScriptFolderPage(session, player, npc, "default", $"{npc.NpcId}-{recipe.NoAdenaPage}.htm");

        if (!NpcScriptConsumeAdena(session, player, rules.CostAdena))
            return null;
        if (!NpcScriptConsumeItem(session, player, scoreId, 1, LedgerTxKind.QuestReward))
            return null;
        if (!NpcScriptGiveItem(session, player, recipe.CrystalItemId, 1))
            return null;
        return SendNpcScriptFolderPage(session, player, npc, "default", $"{npc.NpcId}-{recipe.OkPage}.htm");
    }

    string? ValakasTeleportersBypass(ZoneSession session, ZoneEntity player, ZoneEntity npc, string scriptEvent)
    {
        var rules = NpcScriptAreas.ValakasTeleporters;
        if (!rules.NpcIds.Contains(npc.NpcId))
            return FinishUnhandledScriptPage(session, player, npc, "ValakasTeleporters", scriptEvent, "wrong npc");

        string evt = (scriptEvent ?? "").Trim();
        if (evt.Equals("ENTER", StringComparison.OrdinalIgnoreCase))
        {
            if (player.Inventory?.CountOf(rules.FloatingStoneItemId) < 1)
                return SendNpcScriptFolderPage(session, player, npc, "default", "31540-06.htm");
            if (!NpcScriptConsumeItem(session, player, rules.FloatingStoneItemId, 1, LedgerTxKind.QuestReward))
                return null;
            _valakasHallAllowed.Add(player.ObjectId);
            var hall = rules.HallOfFlames;
            Relocate(player, hall.X, hall.Y, hall.Z);
            return null;
        }

        if (evt.Equals("ENTER_LAIR", StringComparison.OrdinalIgnoreCase))
        {
            if (!_bosses.Catalog.TryGet(rules.BossNpcId, out _))
                return SendNpcScriptFolderPage(session, player, npc, "default", "31385-01.htm");

            if (!_bosses.Schedule.TryView(rules.BossNpcId, out var view))
                return SendNpcScriptFolderPage(session, player, npc, "default", "31385-01.htm");

            bool allow = _valakasHallAllowed.Contains(player.ObjectId);
            bool open =
                view.Status is BossLifeStatus.Alive or BossLifeStatus.Waiting;
            if (open && allow)
            {
                if (_valakasLairPlayerCount >= rules.MaxLairPlayers)
                    return SendNpcScriptFolderPage(session, player, npc, "default", "31385-03.htm");

                _valakasHallAllowed.Remove(player.ObjectId);
                _valakasLairPlayerCount++;
                BossZoneAllowPlayerEntry(110010, player, durationSeconds: 30);
                var tp = rules.LairTeleport;
                Relocate(
                    player,
                    tp.X + Random.Shared.Next(-tp.Spread, tp.Spread),
                    tp.Y + Random.Shared.Next(-tp.Spread, tp.Spread),
                    tp.Z);
                if (view.Status == BossLifeStatus.Alive)
                    _bosses.Schedule.TrySetLifeStatus(rules.BossNpcId, BossLifeStatus.Waiting);
                return null;
            }

            if (view.Status == BossLifeStatus.Fighting)
                return SendNpcScriptFolderPage(session, player, npc, "default", "31385-02.htm");
            if (!allow)
                return SendNpcScriptFolderPage(session, player, npc, "default", "31385-04.htm");
            return SendNpcScriptFolderPage(session, player, npc, "default", "31385-01.htm");
        }

        if (rules.Doors.TryGetValue(evt, out int doorId))
        {
            OpenNpcScriptDoor(doorId, autoCloseMs: 0);
            return null;
        }

        if (evt.Equals("EXIT", StringComparison.OrdinalIgnoreCase))
        {
            var exit = rules.LairExit;
            Relocate(
                player,
                exit.X + Random.Shared.Next(-exit.Spread, exit.Spread),
                exit.Y + Random.Shared.Next(-exit.Spread, exit.Spread),
                exit.Z);
            if (_valakasLairPlayerCount > 0)
                _valakasLairPlayerCount--;
            return null;
        }

        return FinishUnhandledScriptPage(session, player, npc, "ValakasTeleporters", evt, "unknown event");
    }

    string? PaganTeleportersBypass(ZoneSession session, ZoneEntity player, ZoneEntity npc, string scriptEvent)
    {
        var rules = NpcScriptAreas.PaganTeleporters;
        if (!rules.NpcIds.Contains(npc.NpcId))
            return FinishUnhandledScriptPage(session, player, npc, "PaganTeleporters", scriptEvent, "wrong npc");

        string evt = (scriptEvent ?? "").Trim();
        if (evt.Length > 0)
            return FinishUnhandledScriptPage(session, player, npc, "PaganTeleporters", evt, "unknown event");

        if (rules.MirrorTeleports.TryGetValue(npc.NpcId, out var mirror))
        {
            Relocate(player, mirror.X, mirror.Y, mirror.Z);
            return null;
        }

        var inventory = player.Inventory;
        if (inventory == null)
            return FinishUnhandledScriptPage(session, player, npc, "PaganTeleporters", evt, "no inventory");

        switch (npc.NpcId)
        {
            case 32034:
                if (inventory.CountOf(rules.VisitorsMarkItemId) < 1
                    && inventory.CountOf(rules.FadedVisitorsMarkItemId) < 1
                    && inventory.CountOf(rules.PagansMarkItemId) < 1)
                    return SendNpcScriptFolderPage(session, player, npc, "teleporter", "noItem.htm");
                OpenNpcScriptDoor(rules.RoseGateDoorId, rules.DoorCloseMs);
                return SendNpcScriptFolderPage(session, player, npc, "teleporter", "FadedMark.htm");
            case 32035:
                OpenNpcScriptDoor(rules.RoseGateDoorId, rules.DoorCloseMs);
                return SendNpcScriptFolderPage(session, player, npc, "teleporter", "FadedMark.htm");
            case 32036:
                if (inventory.CountOf(rules.PagansMarkItemId) < 1)
                    return SendNpcScriptFolderPage(session, player, npc, "teleporter", "noMark.htm");
                foreach (int doorId in rules.InnerGateDoorIds)
                    OpenNpcScriptDoor(doorId, rules.DoorCloseMs);
                return SendNpcScriptFolderPage(session, player, npc, "teleporter", "openDoor.htm");
            case 32037:
                foreach (int doorId in rules.InnerGateDoorIds)
                    OpenNpcScriptDoor(doorId, rules.DoorCloseMs);
                return SendNpcScriptFolderPage(session, player, npc, "teleporter", "FadedMark.htm");
        }

        if (rules.TalkPages.TryGetValue(npc.NpcId, out var pages))
            return SendNpcScriptFolderPage(session, player, npc, "teleporter", pages.OkPage);
        return FinishUnhandledScriptPage(session, player, npc, "PaganTeleporters", evt, "no talk page");
    }

    string? BaiumBypass(ZoneSession session, ZoneEntity player, ZoneEntity npc, string scriptEvent)
    {
        var rules = NpcScriptAreas.BaiumEntry;
        if (npc.NpcId != rules.VortexNpcId)
            return FinishUnhandledScriptPage(session, player, npc, "Baium", scriptEvent, "wrong npc");

        string evt = (scriptEvent ?? "").Trim();
        if (evt.Length == 0 || evt.Equals("ENTER", StringComparison.OrdinalIgnoreCase))
            evt = "ENTER";
        else
            return FinishUnhandledScriptPage(session, player, npc, "Baium", evt, "unknown event");

        if (!_bosses.Schedule.TryView(rules.BossNpcId, out var view))
            return SendNpcScriptFolderPage(session, player, npc, "default", "31862-03.htm");

        if (view.Status == BossLifeStatus.Dead)
            return SendNpcScriptFolderPage(session, player, npc, "default", "31862-03.htm");
        if (view.Status == BossLifeStatus.Fighting)
            return SendNpcScriptFolderPage(session, player, npc, "default", "31862-02.htm");

        if (player.Inventory?.CountOf(rules.BloodedFabricItemId) < 1)
            return SendNpcScriptFolderPage(session, player, npc, "default", "31862-01.htm");

        if (!NpcScriptConsumeItem(session, player, rules.BloodedFabricItemId, 1, LedgerTxKind.QuestReward))
            return null;
        BossZoneAllowPlayerEntry(110002, player, durationSeconds: 30);
        var tp = rules.TeleportIn;
        Relocate(player, tp.X, tp.Y, tp.Z);
        return null;
    }

    string? FrintezzaBypass(ZoneSession session, ZoneEntity player, ZoneEntity npc, string scriptEvent)
    {
        var rules = NpcScriptAreas.FrintezzaEntry;
        if (npc.NpcId != rules.GuideNpcId)
            return FinishUnhandledScriptPage(session, player, npc, "Frintezza", scriptEvent, "wrong npc");

        string evt = (scriptEvent ?? "").Trim();
        if (evt.Length > 0)
            return FinishUnhandledScriptPage(session, player, npc, "Frintezza", evt, "unknown event");

        if (player.WeightPenaltyLevel >= 3)
        {
            Notice(session, 0,
                "Progress in a quest is possible only when your inventory's weight and volume are less than 80 percent of capacity.");
            return null;
        }

        if (!_bosses.Schedule.TryView(rules.BossNpcId, out var view))
        {
            SendHtml(session, player, npc,
                "<html><body>There is nothing beyond the Magic Force Field. Come back later.<br>(You may not enter because Frintezza is not inside the Imperial Tomb.)</body></html>");
            return null;
        }

        if (view.Status == BossLifeStatus.Dead)
        {
            SendHtml(session, player, npc,
                "<html><body>There is nothing beyond the Magic Force Field. Come back later.<br>(You may not enter because Frintezza is not inside the Imperial Tomb.)</body></html>");
            return null;
        }

        if (view.Status is BossLifeStatus.Waiting or BossLifeStatus.Fighting)
        {
            SendHtml(session, player, npc,
                "<html><body>Someone else is already inside the Magic Force Field. Try again later.</body></html>");
            return null;
        }

        if (_party.Of(player.ObjectId) is not { } party
            || party.LeaderObjectId != player.ObjectId
            || _commandChannel.OfParty(party.PartyId) is not { } channel
            || channel.LeaderObjectId != player.ObjectId)
        {
            SendHtml(session, player, npc,
                "<html><body>No reaction. Contact must be initiated by the Command Channel Leader.</body></html>");
            return null;
        }

        int partyCount = channel.PartyIds.Count;
        if (partyCount < rules.MinParties || partyCount > rules.MaxParties)
        {
            SendHtml(session, player, npc,
                "<html><body>Your command channel needs to have at least 4 parties and a maximum of 5.</body></html>");
            return null;
        }

        if (player.Inventory?.CountOf(rules.ScrollItemId) < 1)
        {
            SendHtml(session, player, npc,
                "<html><body>The Magic Force Field is currently impenetrable. Something else is necessary.<br>(Frintezza's Magic Force Field Removal Scroll may be obtained by completing the \"Journey to a Settlement\" quest.)</body></html>");
            return null;
        }

        if (!NpcScriptConsumeItem(session, player, rules.ScrollItemId, 1, LedgerTxKind.QuestReward))
            return null;

        _bosses.Schedule.TrySetLifeStatus(rules.BossNpcId, BossLifeStatus.Waiting);
        int teleported = 0;
        foreach (int partyId in channel.PartyIds)
        {
            if (_party.PartyById(partyId) is not { } ccParty)
                continue;
            foreach (int memberId in ccParty.MemberIds)
            {
                if (_frintezzaInsideCount + teleported >= rules.MaxPlayersInside)
                    break;
                if (!_byId.TryGetValue(memberId, out var member) || member.Session == null)
                    continue;
                if (member.Level < rules.MinLevel)
                    continue;
                if (Distance3D(member, npc) > rules.EntryRadius)
                    continue;
                var loc = rules.InvadeLocations[_frintezzaLocCycle % rules.InvadeLocations.Count];
                _frintezzaLocCycle++;
                if (_frintezzaLocCycle >= rules.InvadeLocations.Count)
                    _frintezzaLocCycle = 1;
                BossZoneAllowPlayerEntry(110012, member, durationSeconds: 30);
                Relocate(member, loc.X + Random.Shared.Next(50), loc.Y + Random.Shared.Next(50), loc.Z);
                teleported++;
            }
        }

        _frintezzaInsideCount += teleported;
        if (teleported == 0)
        {
            _bosses.Schedule.TrySetLifeStatus(rules.BossNpcId, BossLifeStatus.Alive);
            SendHtml(session, player, npc,
                "<html><body>No eligible command channel members were close enough to enter.</body></html>");
            return null;
        }

        return null;
    }

    void OpenNpcScriptDoor(int doorId, int autoCloseMs)
    {
        if (!TrySetDoorOpen(doorId, open: true))
            ZoneLog.Error($"[npc-script] door id={doorId} missing from data/doors.json");
        else if (autoCloseMs > 0)
            _doorAutoCloseAtMs[doorId] = NowUnixMs() + autoCloseMs;
    }

    string? SendNpcScriptFolderPage(ZoneSession session, ZoneEntity player, ZoneEntity npc, string folder, string fileName)
    {
        string path = $"{folder}/{fileName}";
        if (!TryPage(session.Language, path, out var html) || string.IsNullOrWhiteSpace(html))
        {
            ZoneLog.Error($"[npc-script] missing HTML data/html/{path} for npc {npc.NpcId}");
            SendHtml(session, player, npc,
                $"<html><body>%npcname%:<br>My text is missing:<br>data/html/{path}</body></html>");
            return null;
        }

        SendHtml(session, player, npc, html, path);
        return null;
    }

    bool NpcScriptConsumeAdena(ZoneSession session, ZoneEntity player, int amount) =>
        NpcScriptConsumeItem(session, player, ShopTrade.AdenaItemId, amount, LedgerTxKind.ShopBuy);

    bool NpcScriptConsumeItem(ZoneSession session, ZoneEntity player, int itemId, int count, LedgerTxKind kind)
    {
        var inventory = player.Inventory;
        if (inventory == null || inventory.CountOf(itemId) < count)
            return false;
        return RecordBagChange(player, kind, Fees, () =>
        {
            var changes = new List<InventoryUpdateEntryMsg>();
            if (!Take(inventory, itemId, count, changes))
                return false;
            if (changes.Count > 0)
            {
                FanInventory(session, Collapse(changes));
                SaveInventory(session, inventory);
            }

            return true;
        }, _ => itemId);
    }

    bool NpcScriptGiveItem(ZoneSession session, ZoneEntity player, int itemId, int count)
    {
        var inventory = player.Inventory;
        if (inventory == null)
            return false;
        return RecordBagChange(player, LedgerTxKind.QuestReward, Fees, () =>
        {
            inventory.Add(itemId, count);
            SaveInventory(session, inventory);
            return true;
        }, _ => itemId);
    }

    static double Distance3D(ZoneEntity a, ZoneEntity b)
    {
        long dx = a.X - b.X;
        long dy = a.Y - b.Y;
        long dz = a.Z - b.Z;
        return Math.Sqrt(dx * dx + dy * dy + dz * dz);
    }
}