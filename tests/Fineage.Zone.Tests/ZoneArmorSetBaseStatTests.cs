using Fineage.Game;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>aCis armor set 35xx: STR/INT/… passives fold into live stats and UserInfo.</summary>
public sealed class ZoneArmorSetBaseStatTests
{
    [Fact]
    public void Plated_leather_3511_raises_STR_and_PAtk()
    {
        var game = GameData.LoadDefault();
        var bag = new PlayerInventory(game.Items);
        var player = new ZoneEntity
        {
            ObjectId = 1,
            Kind = ZoneEntityKind.Player,
            ClassId = 0,
            Level = 40,
            Inventory = bag
        };
        var world = TestZoneWorld.Own(new ZoneWorld(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            expertisePenalty: true,
            trainerSpLearn: true,
            adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));

        bag.Equip(bag.Add(23)); // sword for armed PAtk
        int strBare = world.EffectiveAttributes(player).Str;
        int patkBare = world.PlayerStats(player).PAtk;

        bag.Equip(bag.Add(398)); // plated chest
        bag.Equip(bag.Add(418)); // legs
        bag.Equip(bag.Add(2431)); // feet
        world.RefreshGearSkills(player);
        world.RefreshPlayerMaxima(player, fanout: false);

        Assert.Equal(strBare + 4, world.EffectiveAttributes(player).Str);
        Assert.True(world.PlayerStats(player).PAtk > patkBare);

        bag.Unequip(bag.GetEquipped(PaperdollSlot.Chest)!);
        world.RefreshGearSkills(player);
        Assert.Equal(strBare, world.EffectiveAttributes(player).Str);
    }

    [Fact]
    public void Blue_wolf_heavy_3524_adjusts_base_stats_and_derived()
    {
        var game = GameData.LoadDefault();
        var bag = new PlayerInventory(game.Items);
        var player = new ZoneEntity
        {
            ObjectId = 1,
            Kind = ZoneEntityKind.Player,
            ClassId = 0,
            Level = 52,
            Inventory = bag
        };
        var world = TestZoneWorld.Own(new ZoneWorld(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            expertisePenalty: true,
            trainerSpLearn: true,
            adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));

        bag.Equip(bag.Add(23));
        int str0 = world.EffectiveAttributes(player).Str;
        int dex0 = world.EffectiveAttributes(player).Dex;
        int con0 = world.EffectiveAttributes(player).Con;
        int patk0 = world.PlayerStats(player).PAtk;

        bag.Equip(bag.Add(358));
        bag.Equip(bag.Add(2380));
        bag.Equip(bag.Add(2416));
        bag.Equip(bag.Add(5718));
        bag.Equip(bag.Add(5734));
        world.RefreshGearSkills(player);

        var attrs = world.EffectiveAttributes(player);
        Assert.Equal(str0 + 3, attrs.Str);
        Assert.Equal(con0 - 1, attrs.Con);
        Assert.Equal(dex0 - 2, attrs.Dex);
        Assert.True(world.PlayerStats(player).PAtk > patk0);
    }

    [Fact]
    public void BuildUserInfo_base_stats_match_EffectiveAttributes()
    {
        var game = GameData.LoadDefault();
        var bag = new PlayerInventory(game.Items);
        var player = new ZoneEntity
        {
            ObjectId = 1,
            Kind = ZoneEntityKind.Player,
            ClassId = 0,
            Level = 40,
            WireGeneration = 1,
            Inventory = bag
        };
        var world = TestZoneWorld.Own(new ZoneWorld(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            expertisePenalty: true,
            trainerSpLearn: true,
            adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));

        bag.Equip(bag.Add(398));
        bag.Equip(bag.Add(418));
        bag.Equip(bag.Add(2431));
        world.RefreshGearSkills(player);

        var attrs = world.EffectiveAttributes(player);
        var ui = world.BuildUserInfo(player);
        Assert.Equal(attrs.Str, ui.Str);
        Assert.Equal(attrs.Dex, ui.Dex);
        Assert.Equal(attrs.Con, ui.Con);
    }
}