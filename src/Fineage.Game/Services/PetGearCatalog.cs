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

    public static PetGearCatalog LoadDefault(ItemCatalog? items = null)
    {
        var path = TeleportCatalog.FindFile(FileName)
            ?? throw new FileNotFoundException($"Missing game data file: {FileName}.");
        var catalog = Load(path);
        if (items != null)
            catalog.Validate(items);
        return catalog;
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
                throw new InvalidDataException($"{path}: pet group {entry.Key} is missing or empty.");
            npcs[entry.Key] = entry.Value.ToHashSet();
        }
        var items = new Dictionary<int, string>();
        foreach (var (key, cat) in dto.ItemCategory ?? [])
        {
            if (!int.TryParse(key, out int itemId) || string.IsNullOrEmpty(cat))
                throw new InvalidDataException($"{path}: invalid itemCategory entry {key}={cat}.");
            if (items.ContainsKey(itemId))
                throw new InvalidDataException($"{path}: duplicate itemCategory for item {itemId}.");
            items[itemId] = cat;
        }
        return new PetGearCatalog(npcs, items);
    }

    /// <summary>
    /// Every catalogued item must be <c>for_npc</c> and reference a known pet group.
    /// </summary>
    public void Validate(ItemCatalog items)
    {
        foreach (var (itemId, cat) in _categoryByItem)
        {
            if (!_npcsByCategory.ContainsKey(cat))
                throw new InvalidDataException($"pet-gear item {itemId} references unknown group {cat}.");
            if (!items.TryGet(itemId, out var template) || template == null)
                throw new InvalidDataException($"pet-gear item {itemId} has no items.json row.");
            if (!template.ForNpc)
                throw new InvalidDataException($"pet-gear item {itemId} is not for_npc.");
        }
    }

    public int ListedItemCount => _categoryByItem.Count;

    public IReadOnlyCollection<int> ListedItemIds => _categoryByItem.Keys;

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