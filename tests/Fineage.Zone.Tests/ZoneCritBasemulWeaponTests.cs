using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class ZoneCritBasemulWeaponTests
{
    [Fact]
    public async Task Critical_chance_137_basemul_scales_with_dex_base_weapon_kind_independent()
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
            int with = kit.World.PlayerStats(bare).CritRate;
            return (with, without);
        }

        var dagger = await CritPair(Dagger);
        var sword = await CritPair(ShortSword);
        Assert.True(dagger.WithPassive > dagger.Bare);
        Assert.True(sword.WithPassive > sword.Bare);
        Assert.Equal(dagger.WithPassive - dagger.Bare, sword.WithPassive - sword.Bare);
    }
}