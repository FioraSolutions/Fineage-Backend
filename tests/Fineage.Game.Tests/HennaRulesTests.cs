using Fineage.Game;
using Fineage.Game.Services;
using Xunit;

namespace Fineage.Game.Tests;

/// <summary>FIN-1011 PR 3: aCis C6 HennaList stat cap and slot rules.</summary>
public sealed class HennaRulesTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 2)]
    [InlineData(2, 3)]
    [InlineData(3, 3)]
    public void Max_wear_slots_follow_class_rank(int classLevel, int expected) =>
        Assert.Equal(expected, HennaRules.MaxWearSlots(classLevel));

    [Fact]
    public void Positive_stat_totals_cap_at_five_negatives_stay_uncapped()
    {
        var raw = new HennaStatBonus(Str: 7, Con: -8, Dex: 5, Int: 0, Men: -15, Wit: 6);
        var capped = HennaRules.ApplyPositiveCap(raw);
        Assert.Equal(5, capped.Str);
        Assert.Equal(-8, capped.Con);
        Assert.Equal(5, capped.Dex);
        Assert.Equal(5, capped.Wit);
        Assert.Equal(-15, capped.Men);
    }

    [Fact]
    public void Catalog_sum_applies_positive_cap_across_slots()
    {
        const string json = """
            {
              "hennas": [
                { "dyeId": 10, "name": "a", "itemId": 1, "level": 1, "str": 4, "con": 0, "dex": 0, "int": 0, "men": 0, "wit": 0,
                  "wearCount": 1, "wearFee": 0, "cancelCount": 0, "cancelFee": 0, "classIds": [1] },
                { "dyeId": 11, "name": "b", "itemId": 2, "level": 1, "str": 4, "con": 0, "dex": 0, "int": 0, "men": 0, "wit": 0,
                  "wearCount": 1, "wearFee": 0, "cancelCount": 0, "cancelFee": 0, "classIds": [1] }
              ]
            }
            """;
        var catalog = HennaCatalog.Parse(json);
        var sum = catalog.Sum([10, 11, 0]);
        Assert.Equal(5, sum.Str);
    }

    [Fact]
    public void First_class_players_use_only_two_physical_slots()
    {
        ReadOnlySpan<int> dyes = [1, 0, 0];
        Assert.Equal(1, HennaRules.FindEmptySlotIndex(classLevel: 1, dyes));
        dyes = [1, 2, 0];
        Assert.Equal(-1, HennaRules.FindEmptySlotIndex(classLevel: 1, dyes)); // two worn within rank limit
        Assert.Equal(2, HennaRules.FindEmptySlotIndex(classLevel: 2, dyes));
    }

    [Fact]
    public void Duplicate_symbol_detection_honors_active_slot_window()
    {
        ReadOnlySpan<int> dyes = [1, 0, 99];
        Assert.True(HennaRules.IsAlreadyWorn(dyes, 1, classLevel: 1));
        Assert.False(HennaRules.IsAlreadyWorn(dyes, 99, classLevel: 1));
        Assert.True(HennaRules.IsAlreadyWorn(dyes, 99, classLevel: 2));
    }
}