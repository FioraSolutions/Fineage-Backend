using Fineage.Game;
using Fineage.Zone.Augmentation;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class AugmentationTests
{
    [Fact]
    public void Life_stone_table_matches_mobius_8723()
    {
        Assert.True(AugmentationLifeStones.TryGet(8723, out var stone));
        Assert.Equal(AugmentationLifeStones.GradeNone, stone.Grade);
        Assert.Equal(46, stone.MinPlayerLevel);
        Assert.Equal(20, AugmentationLifeStones.GetGemStoneCount(CrystalGrade.C, stone.Grade));
        Assert.Equal(AugmentationLifeStones.GemstoneD, AugmentationLifeStones.GetGemStoneId(CrystalGrade.C));
    }

    [Fact]
    public void Split_variation_id_matches_combine()
    {
        var (a, b) = AugmentationRules.SplitVariationId(0x0001_0002);
        Assert.Equal(2, a);
        Assert.Equal(1, b);
        Assert.Equal(0x0001_0002, AugmentationRules.CombineVariationId(a, b));
    }

    [Fact]
    public void Retail_roller_is_deterministic_with_seeded_random()
    {
        var catalog = AugmentationCatalog.LoadDefault();
        if (!catalog.IsLoaded)
        {
            Assert.Fail("Augmentation data missing in data/augmentation");
            return;
        }

        var template = new ItemTemplate(
            1, "Saber", ItemKind.Weapon, BodySlot.RightHand, "icon", WeaponType.Sword, Crystal: CrystalGrade.C, Enchantable: true);
        var rng = new Random(42);
        var first = AugmentationRoller.RollRetail(catalog, rng, template, 8723, AugmentationLifeStones.GradeNone);
        rng = new Random(42);
        var second = AugmentationRoller.RollRetail(catalog, rng, template, 8723, AugmentationLifeStones.GradeNone);
        Assert.Equal(first, second);
        Assert.True(first.Option1 > 0);
    }

    [Fact]
    public void Validate_target_rejects_augmented_piece()
    {
        var game = GameData.LoadDefault();
        var inv = new PlayerInventory(game.Items, new ItemObjectIdAllocator(100));
        var saber = inv.Add(123, 1);
        inv.SetAugmentation(saber, 10, 0);
        Assert.False(AugmentationRules.ValidateTarget(saber));
    }

    /// <summary>
    /// #1264 review: an equipped augmentation with an unloaded catalog is missing data, not a zero bonus.
    /// The fold must throw naming the catalog path instead of silently returning (0,0,0).
    /// </summary>
    [Fact]
    public void MaxVitalsBonuses_throws_when_catalog_unloaded_but_piece_is_augmented()
    {
        var game = GameData.LoadDefault();
        var inv = new PlayerInventory(game.Items, new ItemObjectIdAllocator(100));
        var ring = inv.Add(123, 1);
        inv.SetAugmentation(ring, 3, 0);
        inv.Equip(ring);

        var ex = Assert.Throws<InvalidOperationException>(
            () => AugmentationStatMods.MaxVitalsBonuses(inv, AugmentationCatalog.Empty));
        Assert.Contains("data/augmentation/options.json", ex.Message);
        Assert.Contains("123", ex.Message);
    }

    /// <summary>
    /// #1264 review: an unknown option id on an equipped piece is missing data. Both the maxima fold and
    /// the older gear-base fold (<see cref="AugmentationStatMods.Apply"/>) must throw with optionId,
    /// itemId and the catalog path — one behaviour, no Warn-and-skip.
    /// </summary>
    [Fact]
    public void Unknown_augmentation_option_throws_with_ids_in_both_folds()
    {
        var game = GameData.LoadDefault();
        var inv = new PlayerInventory(game.Items, new ItemObjectIdAllocator(100));
        var ring = inv.Add(123, 1);
        inv.SetAugmentation(ring, 999_999, 0);
        inv.Equip(ring);

        var catalog = AugmentationCatalog.LoadDefault();
        Assert.True(catalog.IsLoaded, "augmentation catalog must load for this test");

        var ex = Assert.Throws<InvalidOperationException>(
            () => AugmentationStatMods.MaxVitalsBonuses(inv, catalog));
        Assert.Contains("999999", ex.Message);
        Assert.Contains("123", ex.Message);
        Assert.Contains("data/augmentation/options.json", ex.Message);

        var gearEx = Assert.Throws<InvalidOperationException>(() =>
            AugmentationStatMods.Apply(
                new PlayerGearBases(1, 1, 1, 1, 1, 1, 1, 1, false, WeaponType.None, CrystalGrade.None, 0, false, 0, 0, 0),
                inv,
                catalog));
        Assert.Contains("999999", gearEx.Message);
        Assert.Contains("123", gearEx.Message);
        Assert.Contains("data/augmentation/options.json", gearEx.Message);
    }

    /// <summary>
    /// #1265: the gear-skill fold is the third fold over the same options and must share the one
    /// fail-loud resolution rule. An equipped skill augmentation with an unloaded catalog is missing
    /// data, not an empty skill set.
    /// </summary>
    [Fact]
    public void CollectGearSkills_throws_when_catalog_unloaded_but_piece_is_augmented()
    {
        var game = GameData.LoadDefault();
        var inv = new PlayerInventory(game.Items, new ItemObjectIdAllocator(100));
        var ring = inv.Add(123, 1);
        inv.SetAugmentation(ring, 14561, 0);
        inv.Equip(ring);

        var ex = Assert.Throws<InvalidOperationException>(
            () => AugmentationStatMods.CollectGearSkills(inv, AugmentationCatalog.Empty, new Dictionary<int, int>()));
        Assert.Contains("14561", ex.Message);
        Assert.Contains("123", ex.Message);
        Assert.Contains("data/augmentation/options.json", ex.Message);
    }

    /// <summary>
    /// #1265: an unknown option id on an equipped piece must fail loud in the gear-skill fold too —
    /// same <c>ResolveOption</c>, same message, no silent skip.
    /// </summary>
    [Fact]
    public void CollectGearSkills_throws_on_unknown_option_id()
    {
        var game = GameData.LoadDefault();
        var inv = new PlayerInventory(game.Items, new ItemObjectIdAllocator(100));
        var ring = inv.Add(123, 1);
        inv.SetAugmentation(ring, 999_999, 0);
        inv.Equip(ring);

        var catalog = AugmentationCatalog.LoadDefault();
        Assert.True(catalog.IsLoaded, "augmentation catalog must load for this test");

        var ex = Assert.Throws<InvalidOperationException>(
            () => AugmentationStatMods.CollectGearSkills(inv, catalog, new Dictionary<int, int>()));
        Assert.Contains("999999", ex.Message);
        Assert.Contains("123", ex.Message);
        Assert.Contains("data/augmentation/options.json", ex.Message);
    }
}