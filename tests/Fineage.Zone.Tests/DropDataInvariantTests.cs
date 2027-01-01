using Fineage.Game;
using Fineage.Zone.Drops;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>Committed droplists must satisfy roll invariants (FIN-1019).</summary>
public sealed class DropDataInvariantTests
{
    [Fact]
    public void Every_death_and_spoil_row_has_valid_bounds_and_known_item_ids()
    {
        string dataDir = GameData.FindDataDirectory(AppContext.BaseDirectory)!;
        var items = GameData.Load(dataDir).Items;
        var violations = new List<string>();

        foreach (var (npcId, definition) in DropCatalog.Load(dataDir).ByNpcId)
        {
            foreach (var category in definition.Death.Categories)
            {
                foreach (var drop in category.Drops)
                    CheckRow(npcId, "death", drop, items, violations);
            }

            if (definition.Spoil?.Drops is { } spoil)
            {
                foreach (var drop in spoil)
                    CheckRow(npcId, "spoil", drop, items, violations);
            }
        }

        Assert.True(violations.Count == 0, string.Join("\n", violations.Take(30)));
    }

    static void CheckRow(
        int npcId,
        string kind,
        DropItemDefinition drop,
        ItemCatalog items,
        List<string> violations)
    {
        if (drop.ItemId <= 0)
            violations.Add($"npc {npcId} {kind} itemId={drop.ItemId}: id must be positive");
        if (drop.Min <= 0 || drop.Max <= 0)
            violations.Add($"npc {npcId} {kind} itemId={drop.ItemId}: min/max must be positive");
        if (drop.Min > drop.Max)
            violations.Add($"npc {npcId} {kind} itemId={drop.ItemId}: min {drop.Min} > max {drop.Max}");
        if (drop.Chance <= 0)
            violations.Add($"npc {npcId} {kind} itemId={drop.ItemId}: chance must be positive");
        if (!items.TryGet(drop.ItemId, out _))
            violations.Add($"npc {npcId} {kind} itemId={drop.ItemId}: missing item template");
    }
}