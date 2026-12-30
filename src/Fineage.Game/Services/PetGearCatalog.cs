using System.Text.Json;

namespace Fineage.Game.Services;

/// <summary>
/// Mobius Interlude pet-gear <c>categoryType</c> on <c>for_npc</c> items (e.g. ALL_WOLF_GROUP, HATCHLING_GROUP).
/// Data: <c>data/pet-gear-categories.json</c> (imported from Mobius item XML conditions).
/// </summary>
public sealed class PetGearCatalog
{
    public const string FileName = "pet-gear-categories.json";

    readonly Dictionary<string, HashSet<int>> _npcsByCategory;
    readonly Dictionary<int, string> _categoryByItem;

    PetGearCatalog(Dictionary<string, HashSet<int>> npcsByCategory, Dictionary<int, string> categoryByItem)
    {
        _npcsByCategory = npcsByCategory;
        _categoryByItem = categoryByItem;
    }

    public static PetGearCatalog LoadDefault()
    {
        var path = TeleportCatalog.FindFile(FileName);
        if (path == null)
            return Empty;
        return Load(path);
    }

    public static PetGearCatalog Load(string path)
    {
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var dto = JsonSerializer.Deserialize<FileDto>(File.ReadAllText(path), options)
            ?? throw new InvalidDataException($"{path} was empty.");
        var npcs = new Dictionary<string, HashSet<int>>(StringComparer.Ordinal);
        foreach (var entry in dto.PetGroups ?? [])
        {
            if (string.IsNullOrEmpty(entry.Key) || entry.Value is not { Count: > 0 })
                continue;
            npcs[entry.Key] = entry.Value.ToHashSet();
        }
        var items = new Dictionary<int, string>();
        foreach (var (key, cat) in dto.ItemCategory ?? [])
        {
            if (!int.TryParse(key, out int itemId) || string.IsNullOrEmpty(cat))
                continue;
            items[itemId] = cat;
        }
        return new PetGearCatalog(npcs, items);
    }

    public static PetGearCatalog Empty { get; } = new([], []);

    /// <summary>True when this <c>for_npc</c> item's category includes <paramref name="npcId"/>.</summary>
    public bool NpcMayEquip(int itemId, int npcId)
    {
        if (!_categoryByItem.TryGetValue(itemId, out string? cat))
            return false;
        return _npcsByCategory.TryGetValue(cat, out var npcs) && npcs.Contains(npcId);
    }

    public bool TryCategory(int itemId, out string category) =>
        _categoryByItem.TryGetValue(itemId, out category!);

    sealed class FileDto
    {
        public Dictionary<string, List<int>>? PetGroups { get; set; }
        public Dictionary<string, string>? ItemCategory { get; set; }
    }
}