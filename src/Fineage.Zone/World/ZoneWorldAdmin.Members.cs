using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Shops;
using Fineage.Game.Skills;
using Fineage.Protocol;
using Fineage.Zone.NpcHtml;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    BuyListMsg AdminBuyListMsg(Fineage.Game.Shops.BuyListDefinition list)
    {
        long now = NowUnixMs();
        var items = new BuyListItemMsg[list.Products.Count];
        for (int i = 0; i < items.Length; i++)
        {
            var product = list.Products[i];
            items[i] = new BuyListItemMsg
            {
                ItemId = product.ItemId,
                Price = Math.Max(0, product.Price),
                Count = product.Limited ? _shopStock.Available(list.Id, product.ItemId, now) : -1
            };
        }

        return new BuyListMsg
        {
            NpcObjectId = 0,
            ListId = list.Id,
            BaseTaxPercent = 0,
            CastleTaxPercent = 0,
            Items = items
        };
    }

    ShopBalanceMsg AdminBalance(ZoneEntity player)
    {
        long weight = player.Inventory!.TotalWeight;
        return new ShopBalanceMsg
        {
            Adena = player.Inventory.CountOf(Fineage.Game.Shops.ShopTrade.AdenaItemId),
            Weight = weight > int.MaxValue ? int.MaxValue : (int)weight,
            MaxWeight = MaxLoadOf(player),
            Slots = player.Inventory.Items.Count,
            MaxSlots = Fineage.Game.Shops.ShopTrade.SlotLimit(player.Race),
            BaseTaxPercent = 0,
            CastleTaxPercent = 0
        };
    }

    /// <summary>
    /// Mobius <c>AdminLevel.admin_set_level</c>: set exp for the target level, then refresh. Does not SP-grant or
    /// persist NPC-tree rows (trainer testing stays manual); auto-get rows and Expertise follow the same
    /// <see cref="RefreshKnownSkills"/> path as ordinary level-up. On delevel, aCis
    /// <see cref="DecreaseSkillsOnDelevel"/> trims persisted learned rows above level+9 (Expertise without the +9 margin).
    /// </summary>
    string? AdminSetLevel(ZoneSession session, ZoneEntity player, int level)
    {
        var table = _game.Classes?.Experience;
        if (table == null)
            return "bad_request";

        int cap = Math.Min(table.MaxLevel, table.HighestRow);
        if (level < 1)
            level = 1;
        if (level > cap)
            level = cap;

        int previous = player.Level;
        player.Level = level;
        player.Exp = table.ExpToBeLevel(level);

        if (level < previous)
        {
            var before = player.LearnedSkills.ToDictionary();
            DecreaseSkillsOnDelevel(player);
            if (!LearnedSkillMapsEqual(before, player.LearnedSkills))
            {
                _persist.ReplaceLearnedSkills(session,
                    player.LearnedSkills.Select(kv => new StoredSkill(kv.Key, kv.Value)).ToList());
            }
        }

        // Mobius admin_set_level ends with setCurrentHpMp/Cp to maxima after the level change.
        RefreshPlayerDerivedState(player, fillHpMp: true);
        if (level > previous)
        {
            BroadcastSocial(player, SocialActionId.LevelUp);
            if (NetBridge != null)
            {
                NetBridge.FanoutSystemMessage([player.ObjectId], new SystemMessageMsg
                {
                    Id = LevelUpMessageId,
                    Text = "Your level has increased!",
                    Params = []
                });
            }
        }

        FanoutPlayerDerivedState(player);
        SaveQuestProgress(session, player);
        ZoneLog.Info($"admin setlevel object={player.ObjectId} {previous}->{player.Level}");
        return null;
    }

    /// <summary>
    /// Mobius <c>AdminEditChar.admin_setclass</c> → <c>Player.setClassId</c> → <c>rewardSkills()</c> +
    /// <c>broadcastUserInfo()</c>. Combat attrs stay formula-driven; we rebuild cached maxima/speeds/penalties after
    /// the GM skill dump.
    /// </summary>
    string? AdminSetClass(ZoneSession session, ZoneEntity player, int classId)
    {
        if (!PlayerClasses.TryGet(classId, out var template) || template == null)
            return "bad_request";

        int previous = player.ClassId;
        player.ClassId = classId;
        session.ChangeClass(classId);
        // Mobius setClassId: the new tree is rewarded and the old profession's rows must not linger in the book.
        AdminPruneOtherProfessionSkills(session, player);
        AdminGrantAllAvailableClassSkills(session, player);
        RefreshPlayerDerivedState(player, fillHpMp: false);
        FanoutPlayerDerivedState(player);

        _persist.SaveClass(session, classId);
        SaveQuestProgress(session, player);
        ZoneLog.Info($"admin setclass object={player.ObjectId} {previous}->{classId}");
        return null;
    }

    /// <summary>
    /// GM-only: persist every class-tree skill available at the current class/level (autoGet + LearnedByNpc)
    /// into <see cref="ZoneEntity.LearnedSkills"/>, then rebuild the live book. Does not change
    /// <c>FINEAGE_TRAINER_SP_LEARN</c> / ordinary level-up AutoLearn.
    /// </summary>
    void AdminGrantAllAvailableClassSkills(ZoneSession session, ZoneEntity player)
    {
        var rows = PlayerSkillBook.AutoSkills(
            _game.SkillTrees,
            _game.Skills,
            player.ClassId,
            player.Level,
            _game.Classes,
            includeNpcSkills: true);
        bool changed = false;
        foreach (var row in rows)
        {
            if (!player.LearnedSkills.TryGetValue(row.SkillId, out int have) || have < row.Level)
            {
                player.LearnedSkills[row.SkillId] = row.Level;
                changed = true;
            }
        }

        if (changed)
        {
            _persist.ReplaceLearnedSkills(session,
                player.LearnedSkills.Select(kv => new StoredSkill(kv.Key, kv.Value)).ToList());
        }
    }

    /// <summary>
    /// Drop every learned row that belongs to another profession's skill tree (Mobius <c>setClassId</c> after a class
    /// change). Used by <c>//setclass</c>, not <c>//setlevel</c>.
    /// <para>
    /// Fineage persists learned rows per character (<see cref="ZoneEntity.LearnedSkills"/>); without pruning on class
    /// change a Necromancer kept Body To Mind after being turned into a Knight.
    /// </para>
    /// <para>
    /// The test is "this skill id exists in some class skill tree, but none of them is in the character's own class
    /// chain". Rows that no class tree owns — fishing, cursed-weapon, quest and noble skills — are not profession
    /// rows and stay. Rows of the current chain that are above the character level are handled by
    /// <see cref="DecreaseSkillsOnDelevel"/> with Mobius' own nine-level slack.
    /// </para>
    /// </summary>
    /// <returns>The skill ids that left the book.</returns>
    List<int> AdminPruneOtherProfessionSkills(ZoneSession session, ZoneEntity player)
    {
        var removed = new List<int>();
        if (player.LearnedSkills.Count == 0)
            return removed;

        IReadOnlyList<int> chain = _game.Classes != null && _game.Classes.TryGet(player.ClassId, out _)
            ? _game.Classes.ParentChain(player.ClassId)
            : [player.ClassId];

        var ownTree = new HashSet<int>();
        foreach (int chainClassId in chain)
        {
            if (_game.SkillTrees.FindClass(chainClassId) is { } tree)
            {
                foreach (var entry in tree.Skills)
                    ownTree.Add(entry.SkillId);
            }
        }

        // Every skill any class can learn: only a row in this set can be "another profession's" row.
        var anyClassTree = new HashSet<int>();
        foreach (var tree in _game.SkillTrees.Trees)
        {
            foreach (var entry in tree.Skills)
                anyClassTree.Add(entry.SkillId);
        }

        foreach (var (skillId, _) in player.LearnedSkills.ToList())
        {
            if (ownTree.Contains(skillId) || !anyClassTree.Contains(skillId))
                continue;
            player.LearnedSkills.Remove(skillId);
            removed.Add(skillId);
        }

        if (removed.Count == 0)
            return removed;

        _persist.ReplaceLearnedSkills(session,
            player.LearnedSkills.Select(kv => new StoredSkill(kv.Key, kv.Value)).ToList());
        ZoneLog.Info(
            $"admin skill prune object={player.ObjectId} class={player.ClassId} level={player.Level}: " +
            $"removed {removed.Count} other-profession rows [{string.Join(',', removed.Order())}]");
        return removed;
    }

    static string ArgsAfter(string command, string verb)
    {
        command = command.Trim();
        if (command.Length <= verb.Length)
            return "";
        return command[verb.Length..].TrimStart();
    }

    static bool TryNormalizeAdminHtmlPath(string raw, out string relative)
    {
        relative = "";
        string path = raw.Trim().Replace('\\', '/');
        if (path.StartsWith("bypass -h ", StringComparison.OrdinalIgnoreCase))
            path = path["bypass -h ".Length..].TrimStart();
        if (path.Contains("..", StringComparison.Ordinal) || path.Length == 0)
            return false;
        relative = path.StartsWith("admin/", StringComparison.OrdinalIgnoreCase)
            ? path
            : AdminHtmlRoot + path;
        return true;
    }

    static bool TryParseItemCount(string args, out int itemId, out int count)
    {
        itemId = 0;
        count = 1;
        string[] parts = args.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 1 || !int.TryParse(parts[0], out itemId) || itemId <= 0)
            return false;
        if (parts.Length >= 2 && (!int.TryParse(parts[1], out count) || count < 1))
            count = 1;
        return true;
    }

    /// <summary>Apply a chat GM buff pack (<c>//mbuff</c> / <c>//fbuff</c>) at each skill's max level.</summary>
    string? AdminApplyBuffSet(ZoneSession session, ZoneEntity player, int[] skillIds)
    {
        if (skillIds == null || skillIds.Length == 0)
            return "bad_request";

        long now = NowUnixMs();
        int applied = 0;
        foreach (int skillId in skillIds)
        {
            if (skillId <= 0)
                continue;
            var skill = _game.Skills.Find(skillId)
                ?? throw new InvalidOperationException($"admin buffset missing skillId={skillId}");
            int level = Math.Max(1, skill.MaxLevel);
            if (!skill.TryLevelData(level, out var data))
                throw new InvalidOperationException($"admin buffset skill={skillId} missing level={level}");
            ApplyAbnormalFromSkill(
                skill, data, player, now, force: true,
                durationSeconds: Fineage.Zone.Combat.ZoneBuffs.AdminPackDurationSeconds);
            applied++;
        }

        if (applied == 0)
            throw new InvalidOperationException("admin buffset applied zero skills");

        ZoneLog.Info($"admin buffset object={player.ObjectId} applied={applied}");
        return null;
    }

    const int AdminSpawnAhead = 80;
    const int AdminSpawnMaxCount = 20;

    static bool TryParseSpawnArgs(string args, out int npcId, out int count)
    {
        npcId = 0;
        count = 1;
        string[] parts = args.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 1 || !int.TryParse(parts[0], out npcId) || npcId <= 0)
            return false;
        if (parts.Length >= 2)
        {
            if (!int.TryParse(parts[1], out count) || count < 1)
                return false;
            if (count > AdminSpawnMaxCount)
                count = AdminSpawnMaxCount;
        }
        return true;
    }

    /// <summary>
    /// Mobius <c>admin_spawn</c> / <c>admin_spawn_monster</c>: place the NPC template in front of the GM
    /// (~80 units along heading). One-shot — not registered in the respawn book, so an unlocked or
    /// killed treasure chest stays gone instead of coming back on the timer.
    /// </summary>
    string? AdminSpawn(ZoneSession session, ZoneEntity player, int npcId, int count)
    {
        if (!Fineage.Zone.Npcs.NpcCatalog.LoadDefault().ById.TryGetValue(npcId, out var template))
            return "bad_request";

        var ahead = Fineage.Zone.Combat.ZoneCombat.PointAlongHeading(
            player.X, player.Y, player.Heading, AdminSpawnAhead);
        var side = Fineage.Zone.Combat.ZoneCombat.PointAlongHeading(
            0, 0, player.Heading + 16384, 40);

        int spawned = 0;
        for (int i = 0; i < count; i++)
        {
            int shift = count <= 1 ? 0 : i - (count - 1) / 2;
            int x = ahead.X + side.X * shift;
            int y = ahead.Y + side.Y * shift;
            int objectId = AllocateQuestNpcObjectId();
            MaterializeSpawn(
                Fineage.Zone.Spawns.SpawnCatalog.FromTemplate(
                    objectId, template, x, y, player.Z, player.Heading, respawnDelaySeconds: 0),
                _activeMapId);
            FanoutNewNpc(_byId[objectId]);
            spawned++;
        }

        ZoneLog.Info($"admin spawn object={player.ObjectId} npc={npcId} x={ahead.X} y={ahead.Y} count={spawned}");
        return null;
    }

    static bool LearnedSkillMapsEqual(IReadOnlyDictionary<int, int> before, IReadOnlyDictionary<int, int> after)
    {
        if (before.Count != after.Count)
            return false;
        foreach (var (skillId, level) in before)
        {
            if (!after.TryGetValue(skillId, out int have) || have != level)
                return false;
        }

        return true;
    }
}
