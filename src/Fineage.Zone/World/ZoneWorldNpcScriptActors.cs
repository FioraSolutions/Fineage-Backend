using Fineage.Net.Contract;
using Fineage.Zone.Bosses;
using Fineage.Zone.DimensionalRift;
using Fineage.Zone.Punishment;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    string? OracleTeleportBypass(ZoneSession session, ZoneEntity player, ZoneEntity npc, string scriptEvent)
    {
        string evt = (scriptEvent ?? "").Trim();
        if (evt.Equals("Dimensional", StringComparison.OrdinalIgnoreCase))
        {
            var peace = _dimensionalRift.Room(DimensionalRiftSettings.WaitingRoomType, DimensionalRiftSettings.WaitingRoomId);
            Relocate(player, peace.Teleport.X, peace.Teleport.Y, peace.Teleport.Z);
            PlayerZoneChecks.RegisterRiftParticipation(this, player.ObjectId, inside: false);
            return null;
        }
        if (evt.Equals("Return", StringComparison.OrdinalIgnoreCase))
        {
            Relocate(player, 83400, 147943, -3400);
            return null;
        }
        return FinishUnhandledScriptPage(session, player, npc, "OracleTeleport", evt, "unknown event");
    }
    string? TeleportToRaceTrackBypass(ZoneSession session, ZoneEntity player, ZoneEntity npc, string scriptEvent)
    {
        var track = _monsterRaceSettings.Track;
        if ((scriptEvent ?? "").Trim().Equals("TELEPORT", StringComparison.OrdinalIgnoreCase))
        {
            Relocate(player, 15670, 142983, -2705);
            return null;
        }
        if (!_monsterRaceSettings.Enabled)
        {
            SendHtml(session, player, npc, "<html><body>%npcname%:<br>The monster race is not active on this server.</body></html>");
            return null;
        }
        Relocate(player, track.OriginX, track.OriginYBase - track.LaneSpacing * 3, track.OriginZ);
        return null;
    }
    /// <summary>
    /// Mobius <c>ai/others/HealerTrainer</c>: healer-trainer first talk and info pages from
    /// <c>data/html/trainer/</c> (imported from the script folder by <c>tools/import_npc_html.py</c>),
    /// plus the skill-transfer pages. Empty event is first talk ({id}.html).
    /// </summary>
    string? HealerTrainerBypass(ZoneSession session, ZoneEntity player, ZoneEntity npc, string scriptEvent)
    {
        string evt = (scriptEvent ?? "").Trim();
        if (!Fineage.Zone.NpcHtml.NpcHtmlPaths.IsHealerTrainer(npc.NpcId))
        {
            ZoneLog.Error($"[npc-script] HealerTrainer npcId={npc.NpcId} is not a Mobius healer trainer");
            return FinishUnhandledScriptPage(session, player, npc, "HealerTrainer", evt, "not a healer trainer");
        }

        if (evt.Length == 0)
            return SendHealerTrainerPage(session, player, npc, $"{npc.NpcId}.htm");

        if (Fineage.Zone.NpcHtml.NpcHtmlPaths.IsHealerTrainerInfoPage(npc.NpcId, evt))
            return SendHealerTrainerPage(session, player, npc, evt.Replace(".html", ".htm", StringComparison.OrdinalIgnoreCase));

        if (evt.Equals("SkillTransfer", StringComparison.OrdinalIgnoreCase))
            return SendHealerTrainerPage(session, player, npc, "main.htm");

        if (evt.Equals("SkillTransferLearn", StringComparison.OrdinalIgnoreCase))
        {
            if (!HealerTrainerCanTeach(player))
                return SendHealerTrainerPage(session, player, npc, $"{npc.NpcId}-noteach.htm");
            if (!HealerTrainerEligibleForTransfer(player))
                return SendHealerTrainerPage(session, player, npc, "learn-lowlevel.htm");
            // Mobius sends SystemMessageId.THERE_ARE_NO_OTHER_SKILLS_TO_LEARN (750) here: no transfer-skill
            // learn flow exists in Fineage yet, so name the gap instead of inventing a learn.
            ZoneLog.Warn($"[npc-script] HealerTrainer npcId={npc.NpcId} SkillTransferLearn: transfer-skill learning is not ported; player {player.ObjectId} class {player.ClassId} level {player.Level}");
            NotifyLine(player.ObjectId, SysMsgNoOtherSkillsToLearn, "There are no other skills to learn.");
            return null;
        }

        if (evt.Equals("SkillTransferCleanse", StringComparison.OrdinalIgnoreCase))
        {
            if (!HealerTrainerCanTeach(player) || !HealerTrainerEligibleForTransfer(player))
                return SendHealerTrainerPage(session, player, npc, "cleanse-no.htm");
            // Mobius: adena < Config.FEE_DELETE_TRANSFER_SKILLS → SystemMessageId
            // YOU_CANNOT_RESET_THE_SKILL_LINK_BECAUSE_THERE_IS_NOT_ENOUGH_ADENA; that fee and the cleanse
            // flow are not ported, so the fee-less case still names the gap rather than claiming a reset.
            ZoneLog.Warn($"[npc-script] HealerTrainer npcId={npc.NpcId} SkillTransferCleanse: transfer-skill cleanse is not ported; player {player.ObjectId}");
            return SendHealerTrainerPage(session, player, npc, "cleanse-no_skills.htm");
        }

        return FinishUnhandledScriptPage(session, player, npc, "HealerTrainer", evt, "unknown event");
    }

    string? SendHealerTrainerPage(ZoneSession session, ZoneEntity player, ZoneEntity npc, string fileName)
    {
        string path = $"trainer/{fileName}";
        if (!TryPage(session.Language, path, out var html) || string.IsNullOrWhiteSpace(html))
        {
            ZoneLog.Error($"[npc-script] HealerTrainer missing HTML data/html/{path} for npc {npc.NpcId}");
            SendHtml(session, player, npc,
                $"<html><body>%npcname%:<br>My text is missing:<br>data/html/{path}</body></html>");
            return null;
        }

        SendHtml(session, player, npc, html, path);
        return null;
    }

    /// <summary>
    /// Mobius <c>NpcTemplate.canTeach(ClassId)</c> for the healer trainers: the player's class chain must
    /// contain a healer second-class (Bishop 16 / Prophet 17, Elven Elder 30, Shillien Elder 43) or a healer
    /// third-class (Cardinal 97, Eva's Saint 105, Shillien Saint 111). Outside that scope the trainer answers
    /// with the {id}-noteach page. (Fineage npcs.json carries no teach-info table; the chain is the scope.)
    /// </summary>
    bool HealerTrainerCanTeach(ZoneEntity player)
    {
        foreach (int classId in HealerClassChain(player.ClassId))
        {
            if (classId is 16 or 17 or 30 or 43 or 97 or 105 or 111)
                return true;
        }
        return false;
    }

    /// <summary>
    /// Mobius HealerTrainer gates (level 76+ and third class). Class level follows
    /// <c>VillageMasters.Actor</c>: the parent chain length minus one.
    /// </summary>
    bool HealerTrainerEligibleForTransfer(ZoneEntity player) =>
        player.Level >= 76 && HealerClassChain(player.ClassId).Count - 1 >= 3;

    IReadOnlyList<int> HealerClassChain(int classId)
    {
        var classes = _game.Classes;
        return classes != null && classes.TryGet(classId, out _)
            ? classes.ParentChain(classId)
            : [classId];
    }

    /// <summary>Mobius <c>SystemMessageId.THERE_ARE_NO_OTHER_SKILLS_TO_LEARN</c> (750), answered by SkillTransferLearn when no transfer skill can be taught.</summary>
    const int SysMsgNoOtherSkillsToLearn = 750;

    /// <summary>
    /// Mobius <c>custom.RaidbossInfo</c>: level HTML from <c>data/html/raidboss_info/</c>,
    /// digit events place a radar marker on the raid's <see cref="Bosses.BossCatalog"/> spawn.
    /// </summary>
    string? RaidbossInfoBypass(ZoneSession session, ZoneEntity player, ZoneEntity npc, string scriptEvent)
    {
        string evt = (scriptEvent ?? "").Trim();
        if (evt.Length == 0)
            return SendRaidbossInfoPage(session, player, npc, "info.htm");

        if (evt.EndsWith(".htm", StringComparison.OrdinalIgnoreCase)
            || evt.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
        {
            // Mobius only serves known level pages under the script folder — reject path tricks.
            string file = Path.GetFileName(evt);
            if (!file.Equals(evt, StringComparison.OrdinalIgnoreCase)
                || file.Contains("..", StringComparison.Ordinal))
            {
                return FinishUnhandledScriptPage(session, player, npc, "RaidbossInfo", evt, "bad html path");
            }

            return SendRaidbossInfoPage(session, player, npc, file);
        }

        if (int.TryParse(evt, System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out int bossId) && bossId > 0)
        {
            if (!_bosses.Catalog.TryGet(bossId, out var definition))
            {
                ZoneLog.Error($"[npc-script] RaidbossInfo boss npcId={bossId} is not in {BossCatalog.FileName}");
                return null;
            }

            if (!definition.HasWorldSpawnPoint)
            {
                ZoneLog.Error(
                    $"[npc-script] RaidbossInfo boss npcId={bossId} has no world spawn point in {BossCatalog.FileName}");
                return null;
            }

            AddRadarMarker(player, definition.X, definition.Y, definition.Z);
            return null;
        }

        return FinishUnhandledScriptPage(session, player, npc, "RaidbossInfo", evt, "unknown event");
    }

    string? SendRaidbossInfoPage(ZoneSession session, ZoneEntity player, ZoneEntity npc, string fileName)
    {
        string path = $"raidboss_info/{fileName}";
        if (!TryPage(session.Language, path, out var html) || string.IsNullOrWhiteSpace(html))
        {
            ZoneLog.Error($"[npc-script] RaidbossInfo missing HTML data/html/{path}");
            SendHtml(session, player, npc,
                $"<html><body>%npcname%:<br>My text is missing:<br>data/html/{path}</body></html>");
            return null;
        }

        SendHtml(session, player, npc, html);
        return null;
    }

    /// <summary>
    /// Mobius <c>custom.NpcLocationInfo</c>: starter-village guide HTML under
    /// <c>data/html/npc_location_info/</c>; digit events place a radar marker on a spawn of that npcId.
    /// </summary>
    string? NpcLocationInfoBypass(ZoneSession session, ZoneEntity player, ZoneEntity npc, string scriptEvent)
    {
        var catalog = _npcLocationInfo ??= Fineage.Zone.NpcScripts.NpcLocationInfoCatalog.LoadDefault();
        string evt = (scriptEvent ?? "").Trim();
        if (evt.Length == 0)
        {
            if (!catalog.IsGuide(npc.NpcId))
            {
                ZoneLog.Error($"[npc-script] NpcLocationInfo talk npcId={npc.NpcId} is not a guide in {Fineage.Zone.NpcScripts.NpcLocationInfoCatalog.FileName}");
                SendScriptUnavailable(session, player, npc);
                return null;
            }

            return SendNpcLocationInfoPage(session, player, npc, $"{npc.NpcId}.htm");
        }

        if (evt.EndsWith(".htm", StringComparison.OrdinalIgnoreCase)
            || evt.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
        {
            string file = Path.GetFileName(evt);
            if (!file.Equals(evt, StringComparison.OrdinalIgnoreCase)
                || file.Contains("..", StringComparison.Ordinal))
            {
                return FinishUnhandledScriptPage(session, player, npc, "NpcLocationInfo", evt, "bad html path");
            }

            return SendNpcLocationInfoPage(session, player, npc, file);
        }

        if (int.TryParse(evt, System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out int targetNpcId) && targetNpcId > 0)
        {
            if (!catalog.IsRadarTarget(targetNpcId))
            {
                ZoneLog.Error(
                    $"[npc-script] NpcLocationInfo radar npcId={targetNpcId} is not in {Fineage.Zone.NpcScripts.NpcLocationInfoCatalog.FileName}");
                return null;
            }

            if (!TryFindNpcSpawnPoint(targetNpcId, out int x, out int y, out int z))
            {
                ZoneLog.Error(
                    $"[npc-script] NpcLocationInfo radar npcId={targetNpcId} has no world spawn (live or {Spawns.SpawnCatalog.SpawnsDirectoryName}/)");
                return null;
            }

            AddRadarMarker(player, x, y, z);
            return SendNpcLocationInfoPage(session, player, npc, "MoveToLoc.htm");
        }

        return FinishUnhandledScriptPage(session, player, npc, "NpcLocationInfo", evt, "unknown event");
    }

    string? SendNpcLocationInfoPage(ZoneSession session, ZoneEntity player, ZoneEntity npc, string fileName)
    {
        string path = $"npc_location_info/{fileName}";
        if (!TryPage(session.Language, path, out var html) || string.IsNullOrWhiteSpace(html))
        {
            ZoneLog.Error($"[npc-script] NpcLocationInfo missing HTML data/html/{path}");
            SendHtml(session, player, npc,
                $"<html><body>%npcname%:<br>My text is missing:<br>data/html/{path}</body></html>");
            return null;
        }

        SendHtml(session, player, npc, html);
        return null;
    }

    /// <summary>
    /// Mobius <c>custom.ShadowWeapons</c>: coupon pages under <c>data/html/shadow_weapons/</c>
    /// (D-grade 8869 / C-grade 8870).
    /// </summary>
    string? ShadowWeaponsBypass(ZoneSession session, ZoneEntity player, ZoneEntity npc, string scriptEvent)
    {
        _ = scriptEvent;
        bool hasD = player.Inventory != null && player.Inventory.CountOf(ShadowWeaponCouponD) > 0;
        bool hasC = player.Inventory != null && player.Inventory.CountOf(ShadowWeaponCouponC) > 0;
        string file = (hasD, hasC) switch
        {
            (false, false) => "exchange_no.html",
            (false, true) => "exchange_c.html",
            (true, false) => "exchange_d.html",
            (true, true) => "exchange_both.html"
        };
        string path = $"shadow_weapons/{file}";
        if (!TryPage(session.Language, path, out var html) || string.IsNullOrWhiteSpace(html))
        {
            ZoneLog.Error($"[npc-script] ShadowWeapons missing HTML data/html/{path}");
            SendHtml(session, player, npc,
                $"<html><body>%npcname%:<br>My text is missing:<br>data/html/{path}</body></html>");
            return null;
        }

        SendHtml(session, player, npc, html);
        return null;
    }

    const int ShadowWeaponCouponD = 8869;
    const int ShadowWeaponCouponC = 8870;

    Fineage.Zone.NpcScripts.NpcLocationInfoCatalog? _npcLocationInfo;

    bool TryFindNpcSpawnPoint(int npcId, out int x, out int y, out int z)
    {
        foreach (var entity in _byId.Values)
        {
            if (entity.Kind != ZoneEntityKind.Npc || entity.NpcId != npcId || entity.CurHp <= 0)
                continue;
            x = entity.X;
            y = entity.Y;
            z = entity.Z;
            return true;
        }

        foreach (var map in _spawnCatalog.Maps.Values)
        {
            foreach (var row in map.Npcs)
            {
                if (row.NpcId != npcId)
                    continue;
                x = row.X;
                y = row.Y;
                z = row.Z;
                return true;
            }
        }

        x = y = z = 0;
        return false;
    }
}
