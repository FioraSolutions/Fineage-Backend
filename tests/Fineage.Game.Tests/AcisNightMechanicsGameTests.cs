using Fineage.Zone.Combat;
using Fineage.Zone.DayNight;
using Fineage.Zone.Fishing;
using Xunit;

namespace Fineage.Game.Tests;

/// <summary>aCis Interlude C6 night mechanics — pure game-time and fishing rules (#1734 PR7).</summary>
public sealed class AcisNightMechanicsGameTests
{
    [Fact]
    public void Zaken_catalog_matches_datapack_door_row()
    {
        Assert.Equal(21240006, DayNightMechanicsCatalog.ZakenMidnightDoorId);
        Assert.Equal(300_000, DayNightMechanicsCatalog.ZakenMidnightDoorOpenMs);
    }

    [Fact]
    public void Game_day_index_advances_with_ig_midnight_boundaries()
    {
        var refTime = new DateTimeOffset(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);
        long refMs = refTime.ToUnixTimeMilliseconds();
        var gameTime = new ZoneGameTime(refMs);
        Assert.Equal(0, gameTime.GameDay(refMs));
        Assert.Equal(1, gameTime.GameDay(refMs + ZoneGameTime.MillisPerIgDay));
    }

    [Fact]
    public void Night_window_is_ig_hours_zero_through_five()
    {
        long refMs = 1_700_000_000_000L;
        var gameTime = new ZoneGameTime(refMs);
        Assert.True(gameTime.IsNight(refMs));
        Assert.True(gameTime.IsNight(refMs + ZoneGameTime.MillisPerIgDay * 5 / 24));
        Assert.False(gameTime.IsNight(refMs + ZoneGameTime.MillisPerIgDay * 6 / 24));
    }

    [Fact]
    public void Fishing_monster_npc_id_follows_mobius_level_band_formula()
    {
        var d = FishingData.Default;
        Assert.Equal(18319, d.MonsterFor(6)!.NpcId);
        Assert.Equal(18320, d.MonsterFor(16)!.NpcId);
        Assert.Equal(18326, d.MonsterFor(85)!.NpcId);
        Assert.Equal(18319 + Math.Min(40 / 11, 7), d.MonsterFor(40)!.NpcId);
    }

    [Theory]
    [InlineData(8505, true)]
    [InlineData(8484, false)]
    public void Night_lures_are_separate_from_day_lures(int lureId, bool night) =>
        Assert.Equal(night, FishingRules.IsNightLure(lureId));
}