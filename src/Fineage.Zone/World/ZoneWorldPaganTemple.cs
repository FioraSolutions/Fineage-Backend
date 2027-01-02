using Fineage.Accounts;
using Fineage.Game.Economy;
using Fineage.Zone.PaganTemple;

namespace Fineage.Zone.World;

/// <summary>aCis Interlude C6 Pagan Temple gatekeepers and Triol mirrors (#1734 PR8).</summary>
public sealed partial class ZoneWorld
{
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
            case PaganTempleMechanicsCatalog.ChapelEntranceNpcId:
                if (inventory.CountOf(rules.VisitorsMarkItemId) < 1
                    && inventory.CountOf(rules.FadedVisitorsMarkItemId) < 1
                    && inventory.CountOf(rules.PagansMarkItemId) < 1)
                    return SendNpcScriptFolderPage(session, player, npc, "teleporter", "noItem.htm");
                if (inventory.CountOf(rules.VisitorsMarkItemId) >= 1)
                {
                    if (!NpcScriptConsumeItem(session, player, rules.VisitorsMarkItemId, 1, LedgerTxKind.QuestReward))
                        return null;
                    if (!NpcScriptGiveItem(session, player, rules.FadedVisitorsMarkItemId, 1))
                        return null;
                }

                OpenNpcScriptDoor(rules.RoseGateDoorId, rules.DoorCloseMs);
                return SendNpcScriptFolderPage(session, player, npc, "teleporter", "FadedMark.htm");
            case PaganTempleMechanicsCatalog.ChapelExitNpcId:
                OpenNpcScriptDoor(rules.RoseGateDoorId, rules.DoorCloseMs);
                return SendNpcScriptFolderPage(session, player, npc, "teleporter", "FadedMark.htm");
            case PaganTempleMechanicsCatalog.InnerEntranceNpcId:
                if (inventory.CountOf(rules.PagansMarkItemId) < 1)
                    return SendNpcScriptFolderPage(session, player, npc, "teleporter", "noMark.htm");
                foreach (int doorId in rules.InnerGateDoorIds)
                    OpenNpcScriptDoor(doorId, rules.DoorCloseMs);
                return SendNpcScriptFolderPage(session, player, npc, "teleporter", "openDoor.htm");
            case PaganTempleMechanicsCatalog.InnerExitNpcId:
                foreach (int doorId in rules.InnerGateDoorIds)
                    OpenNpcScriptDoor(doorId, rules.DoorCloseMs);
                return SendNpcScriptFolderPage(session, player, npc, "teleporter", "FadedMark.htm");
        }

        if (rules.TalkPages.TryGetValue(npc.NpcId, out var pages))
            return SendNpcScriptFolderPage(session, player, npc, "teleporter", pages.OkPage);
        return FinishUnhandledScriptPage(session, player, npc, "PaganTeleporters", evt, "no talk page");
    }
}