using Fineage.Game;
using Xunit;

namespace Fineage.Game.Tests;

/// <summary>Mobius snapshot parity was replaced by <see cref="AcisSkillTreeParityTests"/> (FIN-1048).</summary>
public sealed class SkillTreeParityTests
{
    [Fact]
    public void Skill_tree_learn_items_exist_in_the_item_catalog()
    {
        var items = GameData.LoadDefault().Items;
        var missing = new List<string>();
        foreach (var tree in GameData.LoadDefault().SkillTrees.Trees)
        {
            foreach (var row in tree.Skills)
            {
                foreach (var item in row.Items)
                {
                    if (!items.TryGet(item.ItemId, out _))
                        missing.Add($"class {tree.ClassId} skill {row.SkillId} item {item.ItemId}");
                }
            }
        }

        Assert.True(missing.Count == 0, string.Join("\n", missing.Take(20)));
    }
}