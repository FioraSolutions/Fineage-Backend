using Fineage.Game.Services;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class AttackableAiScriptCatalogTests
{
    [Fact]
    public void LoadDefault_pins_Monastery_and_SeeThroughSilentMove_npc_lists()
    {
        var catalog = AttackableAiScriptCatalog.LoadDefault();
        Assert.True(catalog.MonasteryWeaponGateNpcIds.Contains(22124));
        Assert.True(catalog.MonasteryWeaponGateNpcIds.Contains(22129));
        Assert.True(catalog.MonasteryAggDamageReactionNpcIds.Contains(22134));
        Assert.True(catalog.SeeThroughSilentMoveNpcIds.Contains(18001));
        Assert.True(catalog.SeeThroughSilentMoveNpcIds.Contains(29013));
        Assert.True(catalog.SeeThroughSilentMove(29009));
        Assert.True(catalog.MonasteryWeaponGate(22127));
        Assert.False(catalog.MonasteryWeaponGate(22128));
    }

    [Fact]
    public void LoadDefault_pins_Fleeing_OlMahum_and_SummonMinions()
    {
        var catalog = AttackableAiScriptCatalog.LoadDefault();
        Assert.True(catalog.FleeingElpy(20432));
        Assert.True(catalog.FleeingVictim(18150));
        Assert.True(catalog.OlMahumGeneral(20438));
        Assert.Equal(40, catalog.FleeVictimMaxOffset);
        Assert.Equal(200, catalog.FleeElpyMaxOffset);
        Assert.True(catalog.TrySummonMinionWave(20767, out var timak));
        Assert.Equal([20768, 20769, 20770], timak.MinionNpcIds);
        Assert.False(timak.MinionsHateAttacker);
        Assert.True(catalog.TrySummonMinionWave(21524, out var blade));
        Assert.True(blade.MinionsHateAttacker);
        Assert.Contains("humiliation", catalog.OlMahumFirstAttackShout, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void LoadDefault_pins_Chests_and_HotSprings_acis_tables()
    {
        var catalog = AttackableAiScriptCatalog.LoadDefault();
        Assert.True(catalog.Chest(18265));
        Assert.True(catalog.Chest(21822));
        Assert.False(catalog.Chest(18257));
        Assert.Equal(40, catalog.ChestIsBoxChancePercent);
        Assert.Equal(2229, catalog.ChestDeluxeKeySkillId);
        Assert.Equal(4143, catalog.ChestSelfDestructSkillId);
        Assert.Equal(60, catalog.ChestKeyOpenChancePercent(2065, 2, 21));
        Assert.Equal(100, catalog.ChestKeyOpenChancePercent(2229, 2, 21));

        Assert.True(catalog.HotSprings(21314));
        Assert.True(catalog.HotSprings(21322));
        Assert.False(catalog.HotSprings(21315));
        Assert.True(catalog.TryHotSpringsDisease(21316, out var flu));
        Assert.Equal(4552, flu);
        Assert.Equal(4554, catalog.HotSpringsMalariaSkillId);
        Assert.Equal(1, catalog.HotSpringsDiseaseChancePercent);
    }

    [Fact]
    public void LoadDefault_pins_Polymorph_Splendor_and_Angel_tables()
    {
        var catalog = AttackableAiScriptCatalog.LoadDefault();
        Assert.True(catalog.TryPolymorphOnAttack(21261, out var transcender));
        Assert.Equal(21262, transcender.NextNpcId);
        Assert.Equal(20, transcender.ChancePercent);
        Assert.True(catalog.TryPolymorphAngel(20830, out int angel));
        Assert.Equal(20859, angel);
        Assert.True(catalog.TryPolymorphAngel(21070, out int angel2));
        Assert.Equal(21071, angel2);
        Assert.True(catalog.TrySplendorTransform(21521, out var claws));
        Assert.Equal(21522, claws.NextNpcId);
        Assert.Equal(SplendorSpawnMode.Replace, claws.SpawnMode);
        Assert.True(catalog.TrySplendorTransform(21539, out var wailing));
        Assert.Equal(SplendorSpawnMode.Clone, wailing.SpawnMode);
        Assert.Equal(100, wailing.ChancePercent);
        Assert.False(catalog.TryPolymorphOnAttack(21521, out _));
    }
}