using Fineage.Game;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class HennaCatalogTests
{
    [Fact]
    public void LoadDefault_has_dye_1_str_plus_con_minus()
    {
        var catalog = HennaCatalog.LoadDefault();
        Assert.True(catalog.Count >= 180);
        Assert.True(catalog.TryGet(1, out var dye));
        Assert.Equal(1, dye.Str);
        Assert.Equal(-3, dye.Con);
        Assert.Equal(0, dye.Dex);
    }

    [Fact]
    public void Sum_stacks_three_slots()
    {
        var catalog = HennaCatalog.LoadDefault();
        var sum = catalog.Sum([1, 2, 0]);
        Assert.Equal(2, sum.Str); // +1 +1
        Assert.Equal(-3, sum.Con);
        Assert.Equal(-3, sum.Dex);
    }

    [Fact]
    public void Sum_applies_positive_cap_from_acis_rules()
    {
        var catalog = HennaCatalog.Parse("""
            {"hennas":[{"dyeId":1,"name":"a","itemId":1,"level":1,"str":3,"con":0,"dex":0,"int":0,"men":0,"wit":0,
            "wearCount":1,"wearFee":0,"cancelCount":1,"cancelFee":0,"classIds":[]},
            {"dyeId":2,"name":"b","itemId":2,"level":1,"str":3,"con":0,"dex":0,"int":0,"men":0,"wit":0,
            "wearCount":1,"wearFee":0,"cancelCount":1,"cancelFee":0,"classIds":[]}]}
            """);
        Assert.Equal(5, catalog.Sum([1, 2]).Str);
        Assert.Equal(6, catalog.SumUncapped([1, 2]).Str);
    }
}
