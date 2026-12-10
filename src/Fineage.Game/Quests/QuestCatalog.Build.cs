using System.Text.Json;

namespace Fineage.Game.Quests;

public sealed partial class QuestCatalog
{
    static QuestDefinition BuildQuest(QuestDto row, ItemCatalog items, string where, string? htmlBaseDir, HashSet<int> seen)
    {
        if (row.Id <= 0)
            throw new InvalidDataException($"{where} has a quest id that is not positive.");
        if (!seen.Add(row.Id))
            throw new InvalidDataException($"{where} repeats quest id {row.Id}.");
        if (string.IsNullOrWhiteSpace(row.Name) || row.Name.Trim().Length > 40)
            throw new InvalidDataException($"{where} quest {row.Id} needs a name of 1..40 characters.");

        var questItems = new List<int>();
        foreach (int itemId in row.QuestItems ?? [])
        {
            if (!items.TryGet(itemId, out _))
                throw new InvalidDataException($"{where} quest {row.Id} quest item {itemId} is unknown.");
            if (itemId == AdenaItemId)
                throw new InvalidDataException($"{where} quest {row.Id} cannot register adena as a quest item.");
            if (questItems.Contains(itemId))
                throw new InvalidDataException($"{where} quest {row.Id} repeats quest item {itemId}.");
            questItems.Add(itemId);
        }

        var dialogs = new List<QuestDialog>();
        foreach (var dialog in row.Dialogs ?? [])
            dialogs.Add(ReadDialog(dialog, items, where, row.Id, htmlBaseDir));

        var rewards = ReadJournalRewards(row.JournalRewards, items, where, row.Id);
        if (row.Hidden)
            CheckHidden(row, dialogs, rewards, where);

        return new QuestDefinition(
            row.Id,
            row.Name.Trim(),
            row.Repeatable,
            row.Hidden ? false : row.Abortable ?? true,
            questItems,
            dialogs,
            rewards)
        {
            Hidden = row.Hidden
        };
    }

    /// <summary>
    /// A hidden script state has no journal entry: nothing may talk about it from the quest list, give it a cond or
    /// journal rewards, or abort it. Such a row would be a journal quest wearing the hidden flag.
    /// </summary>
    static void CheckHidden(QuestDto row, IReadOnlyList<QuestDialog> dialogs, IReadOnlyList<QuestJournalReward> rewards, string where)
    {
        if (row.Repeatable || row.Abortable == true || rewards.Count > 0)
            throw new InvalidDataException(
                $"{where} hidden quest {row.Id} cannot be repeatable, abortable or carry journal rewards.");
        foreach (var dialog in dialogs)
        {
            if (dialog.Hook == QuestHook.Talk)
                throw new InvalidDataException($"{where} hidden quest {row.Id} has a talk step; hidden states have no quest-list entry.");
            if (dialog.Cond != null || dialog.MinCond > 0 || dialog.MaxCond > 0 ||
                dialog.Ops.Any(static op => op is SetCondOp or SetVarOp { Key: QuestProgress.CondVar }))
                throw new InvalidDataException($"{where} hidden quest {row.Id} uses cond; hidden states keep plain vars only.");
        }
    }

    static IReadOnlyList<QuestJournalReward> ReadJournalRewards(
        List<JournalRewardDto>? rows, ItemCatalog items, string where, int questId)
    {
        if (rows is not { Count: > 0 })
            return Array.Empty<QuestJournalReward>();
        var list = new List<QuestJournalReward>(rows.Count);
        foreach (var row in rows)
        {
            string kind = (row.Kind ?? "").Trim().ToLowerInvariant();
            QuestJournalRewardKind wire = kind switch
            {
                "item" => QuestJournalRewardKind.Item,
                "adena" => QuestJournalRewardKind.Adena,
                "exp" => QuestJournalRewardKind.Exp,
                "sp" => QuestJournalRewardKind.Sp,
                _ => throw new InvalidDataException($"{where} quest {questId} journalRewards kind '{row.Kind}' is unknown.")
            };
            ItemTemplate? item = null;
            if (wire == QuestJournalRewardKind.Item)
            {
                if (!items.TryGet(row.ItemId, out item))
                    throw new InvalidDataException($"{where} quest {questId} journalRewards item {row.ItemId} is unknown.");
            }
            string label = row.Label?.Trim() ?? (wire switch
            {
                QuestJournalRewardKind.Adena => "Adena",
                QuestJournalRewardKind.Exp => "Experience",
                QuestJournalRewardKind.Sp => "SP",
                QuestJournalRewardKind.Item => item!.Name,
                _ => ""
            });
            if (row.Count < 1 && wire is QuestJournalRewardKind.Item or QuestJournalRewardKind.Adena)
                throw new InvalidDataException($"{where} quest {questId} journalRewards count must be positive.");
            list.Add(new QuestJournalReward(wire, row.ItemId, row.Count, label));
        }
        return list;
    }

    static QuestDialog ReadDialog(DialogDto dialog, ItemCatalog items, string where, int questId, string? htmlBaseDir = null)
    {
        var hook = ParseHook(dialog.Hook, where, questId);
        var when = ParseWhen(dialog.When, where, questId);
        string evt = (dialog.Event ?? "").Trim();
        if (hook == QuestHook.Event)
        {
            if (!IsEvent(evt))
                throw new InvalidDataException($"{where} quest {questId} has an event name that is not 1..64 letters, digits, '_' or '-'.");
        }
        else if (evt.Length > 0)
        {
            throw new InvalidDataException($"{where} quest {questId} sets event on a {dialog.Hook} step.");
        }

        // npcId 0 = an event with no NPC (Mobius notifyEvent(event, null, player)): timers, tutorial links, client events.
        bool scriptEvent = hook == QuestHook.Event && dialog.NpcId == 0;
        if (dialog.NpcId < 0 || (dialog.NpcId == 0 && !scriptEvent))
            throw new InvalidDataException($"{where} quest {questId} has a step with no npcId.");
        if (dialog.Cond is < 0 or > 255)
            throw new InvalidDataException($"{where} quest {questId} cond must be 0..255.");
        if (dialog.MinCond is < 0 or > 255 || dialog.MaxCond is < 0 or > 255)
            throw new InvalidDataException($"{where} quest {questId} minCond/maxCond must be 0..255.");
        if (dialog.MaxCond > 0 && dialog.MinCond > dialog.MaxCond)
            throw new InvalidDataException($"{where} quest {questId} minCond is above maxCond.");

        var ops = new List<QuestOp>();
        foreach (var op in dialog.Ops ?? [])
            ops.Add(ReadOp(op, items, where, questId, htmlBaseDir));

        string html = ResolveHtml(dialog, htmlBaseDir, where, questId);
        string? htmlKey = HtmlKeyOf(dialog, htmlBaseDir);
        // Mobius addSpawn / teleToLocation events often return null htmltext; allow empty HTML for those steps.
        bool spawnOnly = ops.Exists(static o => o is SpawnNpcOp or TeleportOp or SummonOp or DespawnOp);
        // No-NPC events have no window to answer in (tutorial pages go through tutorial_ui). A first-talk step with no
        // page is Mobius onFirstTalk → npc.showChatWindow(player): the ops run, then the NPC's own chat window opens.
        if (scriptEvent && !string.IsNullOrWhiteSpace(html))
            throw new InvalidDataException($"{where} quest {questId} event '{evt}' has no NPC and cannot answer with html.");
        if (hook is not (QuestHook.Kill or QuestHook.Attack or QuestHook.FirstTalk) && !scriptEvent &&
            string.IsNullOrWhiteSpace(html) && !spawnOnly)
            throw new InvalidDataException($"{where} quest {questId} step needs html.");
        if (ops.Exists(static o => o is NpcDropOp) && hook != QuestHook.Kill)
            throw new InvalidDataException($"{where} quest {questId} npc_drop only runs on a kill step.");
        if (html.Length > 12_000)
            throw new InvalidDataException($"{where} quest {questId} html is longer than 12000 characters.");

        string? whenVar = string.IsNullOrWhiteSpace(dialog.WhenVar) ? null : dialog.WhenVar.Trim();
        string? whenValue = dialog.WhenValue;
        if (whenVar != null && !QuestJournal.IsStoredVar(whenVar, whenValue ?? ""))
            throw new InvalidDataException($"{where} quest {questId} whenVar is not a stored variable.");

        var races = new List<int>();
        foreach (int race in dialog.Races ?? [])
        {
            if (race is < 0 or > 4)
                throw new InvalidDataException($"{where} quest {questId} race must be 0..4 (Human, Elf, Dark Elf, Orc, Dwarf).");
            if (!races.Contains(race))
                races.Add(race);
        }

        if (dialog.MinLevel is < 0 or > 99 || dialog.MaxLevel is < 0 or > 99)
            throw new InvalidDataException($"{where} quest {questId} minLevel/maxLevel must be 0..99.");
        if (dialog.MaxLevel > 0 && dialog.MinLevel > dialog.MaxLevel)
            throw new InvalidDataException($"{where} quest {questId} minLevel is above maxLevel.");

        foreach (int classId in dialog.Classes ?? [])
        {
            if (classId is < 0 or > 136)
                throw new InvalidDataException($"{where} quest {questId} class id {classId} is out of range.");
        }

        return new QuestDialog(dialog.NpcId, hook, evt, when, dialog.Cond, whenVar, whenValue, html, ops,
            races.Count == 0 ? null : races, dialog.MinLevel, dialog.MaxLevel, ReadHasItem(dialog, items, where, questId), Math.Max(1, dialog.MinCount),
            dialog.Party && hook == QuestHook.Kill,
            dialog.Classes is { Count: > 0 } classes ? classes.Distinct().ToArray() : null,
            ReadItemList(dialog.HasItems, items, where, questId, "hasItems"),
            ReadItemList(dialog.LacksItems, items, where, questId, "lacksItems"),
            ReadAtLeast(dialog.AtLeast, items, where, questId),
            ReadItemList(dialog.HasAny, items, where, questId, "hasAny"),
            dialog.IsMage,
            dialog.SubClass,
            ReadChance(dialog.Chance, where, questId),
            ReadVarGate(dialog.VarAtLeast, where, questId, "varAtLeast"),
            ReadVarGate(dialog.VarBelow, where, questId, "varBelow"),
            ReadItemList(dialog.Weapons, items, where, questId, "weapons"),
            ReadAtLeast(dialog.Below, items, where, questId),
            dialog.Everyone && hook == QuestHook.Kill,
            ReadOwned(dialog.Owned, hook, where, questId),
            ReadPetGate(dialog.Pet, where, questId),
            dialog.ByPet,
            Math.Max(0, dialog.MinEnchant),
            ReadItemList(dialog.SumItems, items, where, questId, "sumItems"),
            Math.Max(0, dialog.SumMin),
            dialog.SumMax,
            ReadVarKey(dialog.HoldsVarItem, where, questId, "holdsVarItem"),
            ReadHtmlByVar(dialog.HtmlByVar, htmlBaseDir, where, questId),
            dialog.InRiftPeace,
            dialog.InRift,
            Math.Max(0, dialog.MaxStarted),
            ReadRequiresQuest(dialog, where, questId),
            ReadRequiresQuestPhase(dialog, where, questId),
            dialog.MinCond,
            dialog.MaxCond,
            htmlKey)
        {
            RequiresVarAtLeast = ReadRequiresVar(dialog, dialog.RequiresVarAtLeast, where, questId, "requiresVarAtLeast"),
            RequiresVarBelow = ReadRequiresVar(dialog, dialog.RequiresVarBelow, where, questId, "requiresVarBelow")
        };
    }

    static IReadOnlyDictionary<string, int>? ReadRequiresVar(DialogDto dialog, Dictionary<string, int>? rows, string where, int questId, string field)
    {
        if (rows is not { Count: > 0 })
            return null;
        if ((dialog.RequiresQuest ?? 0) == 0)
            throw new InvalidDataException($"{where} quest {questId} has {field} without requiresQuest.");
        return ReadVarGate(rows, where, questId, field);
    }

    static string? ReadPetGate(string? pet, string where, int questId)
    {
        if (string.IsNullOrWhiteSpace(pet))
            return null;
        return pet is "none" or "out" or "registered" or "other"
            ? pet
            : throw new InvalidDataException($"{where} quest {questId} pet must be none, out, registered or other.");
    }

    static string? ReadVarKey(string? key, string where, int questId, string field)
    {
        if (string.IsNullOrWhiteSpace(key))
            return null;
        return QuestJournal.IsStoredVar(key.Trim(), "0") && key.Trim() != QuestProgress.CondVar
            ? key.Trim()
            : throw new InvalidDataException($"{where} quest {questId} {field} is not a stored variable name.");
    }

    static QuestHtmlByVar? ReadHtmlByVar(HtmlByVarDto? row, string? htmlBaseDir, string where, int questId)
    {
        if (row == null)
            return null;
        string key = ReadVarKey(row.Var, where, questId, "htmlByVar.var")
            ?? throw new InvalidDataException($"{where} quest {questId} htmlByVar needs a var.");
        if (row.Files is not { Count: > 0 } files)
            throw new InvalidDataException($"{where} quest {questId} htmlByVar needs files.");
        var pages = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (value, file) in files)
            pages[value] = ResolveHtml(new DialogDto { HtmlFile = file }, htmlBaseDir, where, questId);
        return new QuestHtmlByVar(key, pages);
    }

    static string? ReadOwned(string? owned, QuestHook hook, string where, int questId)
    {
        if (string.IsNullOrWhiteSpace(owned))
            return null;
        if (hook is not (QuestHook.Kill or QuestHook.Attack) || owned is not ("any" or "solo"))
            throw new InvalidDataException($"{where} quest {questId} owned must be 'any' or 'solo' on a kill / attack step.");
        return owned;
    }

    /// <summary>
    /// Mobius <c>player.getQuestState(Other.class.getSimpleName())</c>. A quest id with no phase, or a phase with no
    /// quest id, is a broken gate rather than a silent no-op: the row would then look unconditional.
    /// </summary>
    static int ReadRequiresQuest(DialogDto dialog, string where, int questId)
    {
        int other = dialog.RequiresQuest ?? 0;
        bool hasPhase = !string.IsNullOrWhiteSpace(dialog.RequiresQuestPhase);
        if (other == 0)
        {
            if (hasPhase)
                throw new InvalidDataException(
                    $"{where} quest {questId} has requiresQuestPhase without requiresQuest.");
            return 0;
        }

        if (other is < 1 or > 9999)
            throw new InvalidDataException($"{where} quest {questId} requiresQuest {other} is out of range.");
        if (other == questId)
            throw new InvalidDataException($"{where} quest {questId} cannot require itself.");
        if (!hasPhase)
            throw new InvalidDataException(
                $"{where} quest {questId} requiresQuest {other} without a requiresQuestPhase.");
        return other;
    }

    static string? ReadRequiresQuestPhase(DialogDto dialog, string where, int questId)
    {
        string? phase = dialog.RequiresQuestPhase?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(phase))
            return null;
        return phase is "started" or "completed"
            ? phase
            : throw new InvalidDataException(
                $"{where} quest {questId} requiresQuestPhase must be 'started' or 'completed', not '{phase}'.");
    }

    static double? ReadChance(double? chance, string where, int questId)
    {
        if (chance is null)
            return null;
        if (chance is <= 0 or > 1)
            throw new InvalidDataException($"{where} quest {questId} chance must be in (0, 1].");
        return chance;
    }

    static IReadOnlyDictionary<string, int>? ReadVarGate(Dictionary<string, int>? rows, string where, int questId, string field)
    {
        if (rows is not { Count: > 0 })
            return null;
        foreach (var key in rows.Keys)
        {
            if (!QuestJournal.IsStoredVar(key, "0") || key == QuestProgress.CondVar)
                throw new InvalidDataException($"{where} quest {questId} {field} key '{key}' is not a counter variable.");
        }
        return new Dictionary<string, int>(rows, StringComparer.Ordinal);
    }

    static IReadOnlyDictionary<int, int>? ReadAtLeast(Dictionary<string, int>? rows, ItemCatalog items, string where, int questId)
    {
        if (rows is not { Count: > 0 })
            return null;
        var map = new Dictionary<int, int>();
        foreach (var pair in rows)
        {
            if (!int.TryParse(pair.Key, out int id) || !items.TryGet(id, out _) || pair.Value < 1)
                throw new InvalidDataException($"{where} quest {questId} atLeast '{pair.Key}' needs a known item and count >= 1.");
            map[id] = pair.Value;
        }

        return map;
    }

    static IReadOnlyList<int>? ReadItemList(List<int>? ids, ItemCatalog items, string where, int questId, string field)
    {
        if (ids is not { Count: > 0 })
            return null;
        foreach (int id in ids)
        {
            if (!items.TryGet(id, out _))
                throw new InvalidDataException($"{where} quest {questId} {field} item {id} is unknown.");
        }

        return ids.Distinct().ToArray();
    }

    static int ReadHasItem(DialogDto dialog, ItemCatalog items, string where, int questId)
    {
        if (dialog.HasItem != 0 && !items.TryGet(dialog.HasItem, out _))
            throw new InvalidDataException($"{where} quest {questId} hasItem {dialog.HasItem} is unknown.");
        return dialog.HasItem;
    }
}
