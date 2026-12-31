using Fineage.Game;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class PlayerBaseStatModsTests
{
    [Fact]
    public void Armor_set_add_sub_folds_before_bonus_table()
    {
        var catalog = GameData.LoadDefault().Classes!;
        Assert.True(catalog.TryGet(0, out var fighter) && fighter != null);
        var mods = new PlayerBaseStatMods();
        mods.Add(new BaseStatFunc(StatSlot.Str, 'a', [4]), 1);
        mods.Add(new BaseStatFunc(StatSlot.Con, 's', [1]), 1);
        var attrs = PlayerEffectiveAttributes.From(
            fighter,
            new HennaStatBonus(0, 0, 0, 0, 0, 0),
            catalog.StatBonuses,
            skillBase: mods);
        Assert.Equal(fighter.Str + 4, attrs.Str);
        Assert.Equal(fighter.Con - 1, attrs.Con);
        Assert.Equal(catalog.StatBonuses.Bonus(StatSlot.Str, fighter.Str + 4), attrs.StrBonus, 5);
    }

    [Fact]
    public void Passives_3511_and_3524_carry_acis_base_stat_rows()
    {
        var catalog = SkillStatEffectCatalog.LoadPassives();
        Assert.True(catalog.TryGet(3511, out var plated));
        Assert.Equal(2, plated.BaseStatFuncs.Count);
        Assert.Contains(plated.BaseStatFuncs, f => f.Slot == StatSlot.Str && f.Op == 'a' && f.ValueAt(1) == 4);
        Assert.Contains(plated.BaseStatFuncs, f => f.Slot == StatSlot.Con && f.Op == 's' && f.ValueAt(1) == 1);

        Assert.True(catalog.TryGet(3524, out var blueWolf));
        Assert.Equal(3, blueWolf.BaseStatFuncs.Count);
        Assert.Contains(blueWolf.Funcs, f => f.Stat == CombatStat.RunSpd);
    }
}