using System.Text.Json;
using Fineage.Game;
using Fineage.Game.Services;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class PetGearCatalogTests
{
    /// <summary>
    /// Mobius lists 133 Interlude <c>for_npc</c> rows; 68 are equippable pet-gear categories in
    /// <c>pet-gear-categories.json</c>. The other 65 have no Mobius <c>categoryType</c> (monster/NPC visuals).
    /// They may still carry a body slot in items.json; pets refuse them because they are not in the catalog.
    /// </summary>
    [Fact]
    public void Pet_gear_catalog_covers_all_equippable_for_npc_pet_items()
    {
        var items = GameData.LoadDefault().Items;
        var gear = PetGearCatalog.LoadDefault(items);
        Assert.Equal(68, gear.ListedItemCount);

        var forNpc = ReadForNpcIds();
        Assert.Equal(133, forNpc.Count);

        var uncovered = forNpc.Except(gear.ListedItemIds).OrderBy(i => i).ToList();
        foreach (int id in uncovered)
        {
            var t = items.Get(id);
            Assert.True(
                IsMonsterOrNpcOnlyForNpc(t.Name),
                $"uncovered for_npc item {id} ({t.Name}) needs a pet-gear category or an updated exclusion rule");
        }
        Assert.Equal(65, uncovered.Count);
    }

    static bool IsMonsterOrNpcOnlyForNpc(string name) =>
        name.Contains("monster", StringComparison.OrdinalIgnoreCase)
        || name.Contains("For NPC", StringComparison.OrdinalIgnoreCase)
        || name.Contains("Giant ", StringComparison.OrdinalIgnoreCase)
        || name.Contains("Nephilim", StringComparison.OrdinalIgnoreCase)
        || name.Contains("Valakas", StringComparison.OrdinalIgnoreCase)
        || name.Contains("Art of Battle", StringComparison.OrdinalIgnoreCase)
        || name.Contains("Lady's Fan", StringComparison.OrdinalIgnoreCase)
        || name is "Dailaon Knife" or "Crokian Blade" or "Doll Knife" or "Nos Sword" or "Parhit Staff"
        || name.StartsWith("Tomb ", StringComparison.Ordinal);

    static HashSet<int> ReadForNpcIds()
    {
        var path = TeleportCatalog.FindFile("items.json")
            ?? throw new FileNotFoundException("items.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var set = new HashSet<int>();
        foreach (var row in doc.RootElement.GetProperty("items").EnumerateArray())
        {
            if (row.TryGetProperty("forNpc", out var flag) && flag.GetBoolean())
                set.Add(row.GetProperty("id").GetInt32());
        }
        return set;
    }
}