using System.Text.Json;
using Fineage.Game;
using Fineage.Game.Services;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class PetGearCatalogTests
{
    /// <summary>
    /// Mobius lists 133 Interlude <c>for_npc</c> rows; 68 are equippable pet-gear categories in
    /// <c>pet-gear-categories.json</c>. The other 65 are non-equippable monster-only weapons/shields.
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
            Assert.False(t.Equippable);
            Assert.True(
                t.Name.Contains("monster", StringComparison.OrdinalIgnoreCase)
                || t.Name.Contains("For NPC", StringComparison.OrdinalIgnoreCase)
                || t.Name.Contains("Giant ", StringComparison.OrdinalIgnoreCase)
                || t.Name.Contains("Nephilim", StringComparison.OrdinalIgnoreCase)
                || t.Name.Contains("Valakas", StringComparison.OrdinalIgnoreCase)
                || t.Name.Contains("Art of Battle", StringComparison.OrdinalIgnoreCase)
                || t.Name.Contains("Lady's Fan", StringComparison.OrdinalIgnoreCase),
                $"uncovered for_npc item {id} ({t.Name}) needs a catalog rule or allowlist reason");
        }
        Assert.Equal(65, uncovered.Count);
    }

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