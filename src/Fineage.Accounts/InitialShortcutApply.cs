using Fineage.Game;
using Fineage.Game.Skills;

namespace Fineage.Accounts;

/// <summary>
/// Mobius <c>InitialShortcutData.registerAllShortcuts</c> skip rules: item shortcuts bind to a live bag
/// object id (level holds item id); missing items and unknown skills are omitted.
/// </summary>
public static class InitialShortcutApply
{
    public static IReadOnlyList<StoredShortcut> Build(
        GameData game,
        int classId,
        int level,
        IReadOnlyList<StoredItem> items)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(items);

        var known = new Dictionary<int, int>();
        foreach (var row in PlayerSkillBook.AutoSkills(
                     game.SkillTrees,
                     game.Skills,
                     classId,
                     level,
                     game.Classes,
                     includeNpcSkills: false))
            known[row.SkillId] = row.Level;

        var rows = new List<StoredShortcut>();
        foreach (var spec in game.InitialShortcuts.ForClass(classId))
        {
            if (TryResolve(spec, items, known, out var stored))
                rows.Add(stored);
        }

        return rows;
    }

    static bool TryResolve(
        InitialShortcutSpec spec,
        IReadOnlyList<StoredItem> items,
        IReadOnlyDictionary<int, int> knownSkills,
        out StoredShortcut stored)
    {
        stored = default!;
        int id = spec.Id;
        int level = spec.Level;

        switch (spec.Type)
        {
            case StoredShortcut.TypeItem:
                if (id <= 0)
                    return false;
                var item = items.FirstOrDefault(i => i.ItemId == id);
                if (item == null || item.ObjectId <= 0)
                    return false;
                id = item.ObjectId;
                level = spec.Id;
                break;
            case StoredShortcut.TypeSkill:
                if (id <= 0 || !knownSkills.ContainsKey(id))
                    return false;
                level = knownSkills[id];
                break;
            case StoredShortcut.TypeAction:
                if (id < 0)
                    return false;
                level = Math.Max(0, level);
                break;
            default:
                return false;
        }

        var row = new StoredShortcut(spec.Slot, spec.Page, spec.Type, id, level);
        return row.IsValid && (stored = row) != null;
    }
}