using Fineage.QaBots.Oracle;
using Fineage.Zone.Combat;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// aCis <c>Formulas.calcHpRegen</c> / <c>calcMpRegen</c> init terms
/// (<c>ref/acis-382-stable/Formulas.java</c>, <c>CreatureTemplate</c> defaults).
/// </summary>
public sealed class ZoneRegenFormulaTests
{
    const double ConBonus = 1.58;
    const double MenBonus = 1.28;

    [Fact]
    public void Zone_regen_matches_pinned_acis_init_math()
    {
        Assert.Equal(PinnedAcisRegenFormulas.HpInit(40, 1.5, ConBonus), ZoneRegen.HpInit(40, 1.5, ConBonus), 9);
        Assert.Equal(PinnedAcisRegenFormulas.MpInit(40, 0.9, MenBonus), ZoneRegen.MpInit(40, 0.9, MenBonus), 9);
        Assert.Equal(PinnedAcisRegenFormulas.CpInit(40, 1.5, ConBonus), ZoneRegen.CpInit(40, 1.5, ConBonus), 9);
    }

    [Fact]
    public void Level_one_standing_hp_matches_acis_template_default_and_level_add()
    {
        // 1.5 + 0.5 = 2.0, × levelMod(1)=0.9 × CON 1.58, posture applied after calcStat in the world.
        double init = ZoneRegen.HpInit(level: 1, ZoneRegen.DefaultBaseHpReg, ConBonus);
        Assert.Equal(2.0 * 0.9 * ConBonus, init, 6);
    }

    [Fact]
    public void Level_ten_uses_half_point_add_not_Mobius_table_row()
    {
        double acisInit = ZoneRegen.HpInit(10, ZoneRegen.DefaultBaseHpReg, ConBonus);
        Assert.Equal((1.5 + 0.5) * ZoneRegen.LevelMod(10) * ConBonus, acisInit, 6);
        Assert.NotEqual(2.45 * ZoneRegen.LevelMod(10) * ConBonus, acisInit, 6);
    }

    [Fact]
    public void Posture_multipliers_match_acis()
    {
        double baseInit = ZoneRegen.HpInit(20, ZoneRegen.DefaultBaseHpReg, ConBonus);
        Assert.Equal(baseInit * 1.1, baseInit * ZoneRegen.PostureMultiplier(ZoneRegen.Posture.Standing), 6);
        Assert.Equal(baseInit * 1.5, baseInit * ZoneRegen.PostureMultiplier(ZoneRegen.Posture.Sitting), 6);
        Assert.Equal(baseInit * 0.7, baseInit * ZoneRegen.PostureMultiplier(ZoneRegen.Posture.Running), 6);
        Assert.Equal(baseInit, baseInit * ZoneRegen.PostureMultiplier(ZoneRegen.Posture.Walking), 6);
    }

    [Fact]
    public void Mp_level_add_steps_every_ten_levels()
    {
        Assert.Equal(0.9 + 0.3 * 1.9, ZoneRegen.MpInit(20, ZoneRegen.DefaultBaseMpReg, MenBonus) / (ZoneRegen.LevelMod(20) * MenBonus), 6);
        Assert.Equal(0.9, ZoneRegen.MpInit(1, ZoneRegen.DefaultBaseMpReg, MenBonus) / (ZoneRegen.LevelMod(1) * MenBonus), 6);
    }

    [Fact]
    public void Init_below_one_floors_before_stat_fold()
    {
        double idle = ZoneRegen.MpInit(level: 1, ZoneRegen.DefaultBaseMpReg, menBonus: 0.5);
        Assert.Equal(1.0, idle, 6);
    }

    [Fact]
    public void Festival_multiplier_decreases_with_planar_distance_squared()
    {
        double atCenter = ZoneRegen.FestivalRegenMultiplier(100, 200, 100, 200);
        Assert.Equal(1.0, atCenter, 6);
        double away = ZoneRegen.FestivalRegenMultiplier(110, 200, 100, 200);
        Assert.Equal(1.0 - 100 * 0.0005, away, 6);
        Assert.Equal(PinnedAcisRegenFormulas.FestivalRegenMultiplier(110, 200, 100, 200), away, 9);
    }
}