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
    /// plus the skill-transfer pages. Empty event is first talk ({id}.html). Which templates the script
    /// owns comes from <c>data/npc-scripts.json</c> (<c>HealerTrainer.npcIds</c>), read through
    /// <see cref="Fineage.Game.Services.NpcScriptRegistry.HandlesNpc"/> — never a C# id list.
    /// </summary>
    string? HealerTrainerBypass(ZoneSession session, ZoneEntity player, ZoneEntity npc, string scriptEvent)
    {
        string evt = (scriptEvent ?? "").Trim();
        if (!NpcScripts.HandlesNpc("HealerTrainer", npc.NpcId))
        {
            ZoneLog.Error($"[npc-script] HealerTrainer npcId={npc.NpcId} is not listed in data/{Fineage.Game.Services.NpcScriptRegistry.FileName} under HealerTrainer");
            return FinishUnhandledScriptPage(session, player, npc, "HealerTrainer", evt, "not a healer trainer");
        }

        if (evt.Length == 0)
            return SendHealerTrainerPage(session, player, npc, $"{npc.NpcId}.htm");

        // Event pages are decided by data, not by a filename list: a Mobius script writes
        // `Quest HealerTrainer {id}-1.html` (or {id}.htm); that page exists only when the catalog
        // holds trainer/{id}-*.htm for this npc. Serving a different npc's {id'}-*.htm by accident,
        // or silently dropping the event, are both wrong — name the expected path and fail loud.
        if (TryHealerTrainerEventPage(npc.NpcId, evt, out string eventPage))
            return SendHealerTrainerPage(session, player, npc, eventPage);
        if (IsHealerTrainerPageEvent(npc.NpcId, evt))
        {
            ZoneLog.Error($"[npc-script] HealerTrainer missing HTML data/html/trainer/{evt.Replace(".html", ".htm", StringComparison.OrdinalIgnoreCase)} for npc {npc.NpcId} (event '{evt}')");
            return FinishUnhandledScriptPage(session, player, npc, "HealerTrainer", evt, "missing event page in data/html/trainer/");
        }

        if (evt.Equals("SkillTransfer", StringComparison.OrdinalIgnoreCase))
            return SendHealerTrainerPage(session, player, npc, "main.htm");

        if (evt.Equals("SkillTransferLearn", StringComparison.OrdinalIgnoreCase))
        {
            if (!HealerTrainerCanTeach(player))
                return SendHealerTrainerPage(session, player, npc, $"{npc.NpcId}-noteach.htm");
            if (!HealerTrainerEligibleForTransfer(player))
                return SendHealerTrainerPage(session, player, npc, "learn-lowlevel.htm");
            return HealerTrainerSkillTransferLearn(session, player);
        }

        if (evt.Equals("SkillTransferCleanse", StringComparison.OrdinalIgnoreCase))
        {
            if (!HealerTrainerCanTeach(player) || !HealerTrainerEligibleForTransfer(player))
                return SendHealerTrainerPage(session, player, npc, "cleanse-no.htm");
            return HealerTrainerSkillTransferCleanse(session, player, npc);
        }

        return FinishUnhandledScriptPage(session, player, npc, "HealerTrainer", evt, "unknown event");
    }

    /// <summary>
    /// True when <paramref name="evt"/> names a page of this npc's own script folder:
    /// <c>{npcId}.htm{l}</c> (first talk by file name) or <c>{npcId}-*.htm{l}</c> — decided by the
    /// name pattern against the npc id, never by enumerating which ids have such pages.
    /// </summary>
    static bool IsHealerTrainerPageEvent(int npcId, string evt)
    {
        string id = npcId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        foreach (string suffix in new[] { ".htm", ".html" })
        {
            if (evt.Equals(id + suffix, StringComparison.OrdinalIgnoreCase))
                return true;
            string prefix = id + "-";
            if (evt.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                evt.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) &&
                evt.Length > prefix.Length + suffix.Length)
                return true;
        }

        return false;
    }

    /// <summary>
    /// The catalog form of a page event: <c>{npcId}.html</c> → <c>{npcId}.htm</c> and
    /// <c>{npcId}-1.html</c> → <c>{npcId}-1.htm</c>, when that file is actually in the catalog.
    /// A page event for a file the catalog does not hold is not served from another npc's page.
    /// </summary>
    bool TryHealerTrainerEventPage(int npcId, string evt, out string pageFile)
    {
        pageFile = "";
        if (!IsHealerTrainerPageEvent(npcId, evt))
            return false;
        string candidate = evt.EndsWith(".html", StringComparison.OrdinalIgnoreCase)
            ? evt[..^5] + ".htm"
            : evt;
        if (!_html.Contains($"trainer/{candidate}"))
            return false;
        pageFile = candidate;
        return true;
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
    /// third-class (Cardinal 97, Eva's Saint 105, Shillien Saint 112). Outside that scope the trainer answers
    /// with the {id}-noteach page. (Fineage npcs.json carries no teach-info table; the chain is the scope.)
    /// </summary>
    bool HealerTrainerCanTeach(ZoneEntity player)
    {
        foreach (int classId in HealerClassChain(player.ClassId))
        {
            if (classId is 16 or 17 or 30 or 43 or 97 or 105 or 112)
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

    Fineage.Game.Services.NewbieCouponCatalog? _newbieCoupons;

    Fineage.Game.Services.NewbieCouponCatalog NewbieCoupons =>
        _newbieCoupons ??= Fineage.Game.Services.NewbieCouponCatalog.LoadDefault();

    /// <summary>aCis Interlude C6 <c>custom.MissQueen</c>: apprentice / traveler weapon coupons and multisell warehouse.</summary>
    string? MissQueenBypass(ZoneSession session, ZoneEntity player, ZoneEntity npc, string scriptEvent)
    {
        var rules = NewbieCoupons;
        if (!rules.Enabled)
            return SendMissQueenPage(session, player, npc, string.IsNullOrWhiteSpace(scriptEvent) ? "31760.htm" : scriptEvent);

        if (!rules.NpcIds.Contains(npc.NpcId))
        {
            ZoneLog.Error($"[npc-script] MissQueen npcId={npc.NpcId} is not listed in data/{Fineage.Game.Services.NewbieCouponCatalog.FileName}");
            return FinishUnhandledScriptPage(session, player, npc, Fineage.Game.Services.NewbieCouponCatalog.ScriptId, scriptEvent, "wrong npc");
        }

        if (string.IsNullOrWhiteSpace(scriptEvent))
            return SendMissQueenPage(session, player, npc, "31760.htm");

        if (_game.Items.Require(rules.ApprenticeCouponItemId) is null)
            ZoneLog.Error($"[npc-script] MissQueen missing item id={rules.ApprenticeCouponItemId} in data/items.json");
        if (_game.Items.Require(rules.TravelerCouponItemId) is null)
            ZoneLog.Error($"[npc-script] MissQueen missing item id={rules.TravelerCouponItemId} in data/items.json");

        int classLevel = ClassLevelOf(player);
        int level = player.Level;
        int pk = player.PkKills;
        int mask = player.NewbieRewardMask;

        if (scriptEvent.Equals("newbie_give_coupon", StringComparison.OrdinalIgnoreCase))
        {
            if (level < rules.MinLevel || level > rules.MaxLevel || pk != 0 || classLevel != 0)
                return SendMissQueenPage(session, player, npc, "31760-3.htm");
            if ((mask & Fineage.Game.Services.NewbieCouponCatalog.ApprenticeCouponBit) != 0)
                return SendMissQueenPage(session, player, npc, "31760-1.htm");
            player.NewbieRewardMask = mask | Fineage.Game.Services.NewbieCouponCatalog.ApprenticeCouponBit;
            _persist.SaveNewbieRewardMask(session, player.NewbieRewardMask);
            if (!NpcScriptGiveItem(session, player, rules.ApprenticeCouponItemId, 1))
                return "bad_request";
            return SendMissQueenPage(session, player, npc, "31760-2.htm");
        }

        if (scriptEvent.Equals("traveller_give_coupon", StringComparison.OrdinalIgnoreCase))
        {
            if (level < rules.MinLevel || level > rules.MaxLevel || pk != 0 || classLevel != 1)
                return SendMissQueenPage(session, player, npc, "31760-6.htm");
            if ((mask & Fineage.Game.Services.NewbieCouponCatalog.TravelerCouponBit) != 0)
                return SendMissQueenPage(session, player, npc, "31760-4.htm");
            player.NewbieRewardMask = mask | Fineage.Game.Services.NewbieCouponCatalog.TravelerCouponBit;
            _persist.SaveNewbieRewardMask(session, player.NewbieRewardMask);
            if (!NpcScriptGiveItem(session, player, rules.TravelerCouponItemId, 1))
                return "bad_request";
            return SendMissQueenPage(session, player, npc, "31760-5.htm");
        }

        if (scriptEvent.EndsWith(".htm", StringComparison.OrdinalIgnoreCase) ||
            scriptEvent.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
            return SendMissQueenPage(session, player, npc, scriptEvent);

        return FinishUnhandledScriptPage(session, player, npc, Fineage.Game.Services.NewbieCouponCatalog.ScriptId, scriptEvent, "unknown event");
    }

    string? SendMissQueenPage(ZoneSession session, ZoneEntity player, ZoneEntity npc, string fileName)
    {
        string path = $"miss_queen/{fileName}";
        if (!TryPage(session.Language, path, out var html) || string.IsNullOrWhiteSpace(html))
        {
            ZoneLog.Error($"[npc-script] MissQueen missing HTML data/html/{path}");
            SendHtml(session, player, npc,
                $"<html><body>%npcname%:<br>My text is missing:<br>data/html/{path}</body></html>");
            return null;
        }

        SendHtml(session, player, npc, html);
        return null;
    }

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
