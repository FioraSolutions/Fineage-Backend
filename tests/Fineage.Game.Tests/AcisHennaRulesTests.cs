using Fineage.Game;
using Fineage.Game.Services;
using Xunit;

namespace Fineage.Game.Tests;

/// <summary>FIN-1011 PR 3: aCis C6 henna slot gates and +5 positive stat cap.</summary>
public sealed class AcisHennaRulesTests
{
    const string MiniCatalog = """
        {
          "hennas": [
            {"dyeId": 101, "name": "str2", "itemId": 1, "level": 1, "str": 2, "con": 0, "dex": 0, "int": 0, "men": 0, "wit": 0,
             "wearCount": 1, "wearFee": 0, "cancelCount": 1, "cancelFee": 0, "classIds": [1]},
            {"dyeId": 102, "name": "str2b", "itemId": 2, "level": 1, "str": 2, "con": 0, "dex": 0, "int": 0, "men": 0, "wit": 0,
             "wearCount": 1, "wearFee": 0, "cancelCount": 1, "cancelFee": 0, "classIds": [1]},
            {"dyeId": 103, "name": "str2c", "itemId": 3, "level": 1, "str": 2, "con": 0, "dex": 0, "int": 0, "men": 0, "wit": 0,
             "wearCount": 1, "wearFee": 0, "cancelCount": 1, "cancelFee": 0, "classIds": [1]},
            {"dyeId": 201, "name": "con-", "itemId": 4, "level": 1, "str": 0, "con": -4, "dex": 0, "int": 0, "men": 0, "wit": 0,
             "wearCount": 1, "wearFee": 0, "cancelCount": 1, "cancelFee": 0, "classIds": [1]}
          ]
        }
        """;

    static HennaCatalog Catalog => HennaCatalog.Parse(MiniCatalog, "mini-henna.json");

    [Theory]
    [InlineData(0, 10, 0)]
    [InlineData(0, 25, 0)]
    [InlineData(1, 19, 0)]
    [InlineData(1, 20, 2)]
    [InlineData(1, 35, 2)]
    [InlineData(2, 39, 2)]
    [InlineData(2, 40, 3)]
    [InlineData(3, 80, 3)]
    public void MaxSlots_follows_class_tier_and_level_gates(int classLevel, int playerLevel, int expected) =>
        Assert.Equal(expected, AcisHennaRules.MaxSlots(classLevel, playerLevel));

    [Fact]
    public void Positive_stat_bonus_caps_at_five_across_three_dyes()
    {
        var catalog = Catalog;
        var raw = catalog.SumUncapped([101, 102, 103]);
        Assert.Equal(6, raw.Str);

        var capped = AcisHennaRules.RecalculateStats(catalog, [101, 102, 103]);
        Assert.Equal(5, capped.Str);
    }

    [Fact]
    public void Negative_stat_bonus_is_not_capped()
    {
        var catalog = Catalog;
        var capped = AcisHennaRules.RecalculateStats(catalog, [201, 201, 201]);
        Assert.Equal(-12, capped.Con);
    }

    [Fact]
    public void Duplicate_symbol_detected_in_any_slot()
    {
        int[] worn = [101, 0, 0];
        Assert.True(AcisHennaRules.IsDuplicate(worn, 101));
        Assert.False(AcisHennaRules.IsDuplicate(worn, 102));
    }

    [Fact]
    public void FindEmptySlot_respects_max_slots_not_physical_array()
    {
        int[] worn = [101, 0, 0];
        Assert.Equal(1, AcisHennaRules.FindEmptySlot(2, worn));
        Assert.Equal(-1, AcisHennaRules.FindEmptySlot(1, worn));
    }
}