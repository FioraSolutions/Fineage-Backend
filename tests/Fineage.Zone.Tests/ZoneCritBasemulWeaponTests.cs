using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class ZoneCritBasemulWeaponTests
{
    [Fact]
    public async Task Critical_chance_137_basemul_delta_scales_with_weapon_crit_sword_vs_dagger()
    {
        const int CriticalChance = 137;
        const int Dagger = 10;
        const int ShortSword = 1;
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);

        async Task<(int WithPassive, int Bare)> CritPair(int weaponId)
        {
            var (_, bare) = await kit.EnterAsync(classId: 0, level: 40);
            bare.Inventory!.Equip(bare.Inventory.Add(weaponId));
            kit.World.RefreshGearSkills(bare);
            int without = kit.World.PlayerStats(bare).CritRate;
            bare.KnownSkills[CriticalChance] = 3;
            ZoneWorld.InvalidatePlayerStatModsCache(bare);
            int with = kit.World.PlayerStats(bare).CritRate;
            return (with, without);
        }

        var dagger = await CritPair(Dagger);
        var sword = await CritPair(ShortSword);
        Assert.True(dagger.WithPassive > dagger.Bare);
        Assert.True(sword.WithPassive > sword.Bare);
        int daggerDelta = dagger.WithPassive - dagger.Bare;
        int swordDelta = sword.WithPassive - sword.Bare;
        Assert.NotEqual(daggerDelta, swordDelta);
        Assert.Equal(swordDelta * 12, daggerDelta * 8, tolerance: 8);
    }
}