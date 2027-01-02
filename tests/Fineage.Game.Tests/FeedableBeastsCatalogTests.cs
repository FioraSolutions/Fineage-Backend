using Fineage.Game.Services;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class FeedableBeastsCatalogTests
{
    [Fact]
    public void LoadDefault_pins_spice_skills_and_Alpen_species_stages()
    {
        var catalog = FeedableBeastsCatalog.LoadDefault();
        Assert.Equal(2188, catalog.GoldenSpiceSkillId);
        Assert.Equal(2189, catalog.CrystalSpiceSkillId);
        Assert.Equal(6643, catalog.GoldenSpiceItemId);
        Assert.Equal(6644, catalog.CrystalSpiceItemId);

        Assert.True(catalog.IsFeedableBeast(21451));
        Assert.True(catalog.IsFeedableBeast(21507));
        Assert.True(catalog.IsTamedBeast(16013));
        Assert.True(catalog.IsTamedBeast(16018));

        Assert.True(catalog.TryGetGrowth(21451, out var kook0));
        Assert.Equal(0, kook0.GrowthLevel);
        Assert.Equal(100, kook0.GrowthChancePercent);
        Assert.NotNull(kook0.Golden);
        Assert.Equal([21452, 21453, 21454, 21455], kook0.Golden!.RandomNpcIds);

        Assert.True(catalog.TryGetGrowth(21470, out var buffalo0));
        Assert.Equal(0, buffalo0.GrowthLevel);

        Assert.True(catalog.TryGetGrowth(21489, out var cougar0));
        Assert.Equal(0, cougar0.GrowthLevel);

        Assert.True(catalog.TryGetGrowth(21460, out var kook2));
        Assert.Equal(2, kook2.GrowthLevel);
        Assert.Equal(25, kook2.GrowthChancePercent);
        Assert.NotNull(kook2.Golden);
        Assert.Equal(FeedableBeastFoodMode.Stage2Branch, kook2.Golden!.Mode);
        Assert.Equal(16017, kook2.Golden.TamedFighterNpcId);
        Assert.Equal(16018, kook2.Golden.TamedMageNpcId);

        Assert.True(catalog.MadCowPolymorph.ContainsKey(21824));
        Assert.Equal(21468, catalog.MadCowPolymorph[21824]);
    }
}