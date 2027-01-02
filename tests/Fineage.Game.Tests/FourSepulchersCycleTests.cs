using Fineage.Zone.FourSepulchers;
using Xunit;

namespace Fineage.Game.Tests;

/// <summary>aCis Interlude C6 Four Sepulchers hourly cycle (#1734 PR10).</summary>
public sealed class FourSepulchersCycleTests
{
    static readonly FourSepulchersSettings Settings = FourSepulchersSettings.Default;

    [Theory]
    [InlineData(0, FourSepulchersPhase.Entry)]
    [InlineData(4, FourSepulchersPhase.Entry)]
    [InlineData(5, FourSepulchersPhase.Attack)]
    [InlineData(54, FourSepulchersPhase.Attack)]
    [InlineData(55, FourSepulchersPhase.Cooldown)]
    [InlineData(59, FourSepulchersPhase.Cooldown)]
    public void Phase_boundaries_match_five_fifty_five_minute_cycle(int minute, FourSepulchersPhase expected) =>
        Assert.Equal(expected, FourSepulchersCycle.PhaseAt(minute, Settings));

    [Fact]
    public void Shadow_layout_rotates_with_wall_hour() =>
        Assert.Equal(3, FourSepulchersCycle.ShadowLayoutIndex(new DateTimeOffset(2027, 1, 2, 3, 0, 0, TimeSpan.Zero)));

    [Fact]
    public void Custom_settings_rephase_entry_window()
    {
        var custom = new FourSepulchersSettings { EntryMinutes = 10, AttackMinutes = 45, CooldownMinutes = 5 };
        Assert.Equal(FourSepulchersPhase.Entry, FourSepulchersCycle.PhaseAt(9, custom));
        Assert.Equal(FourSepulchersPhase.Attack, FourSepulchersCycle.PhaseAt(10, custom));
        Assert.Equal(FourSepulchersPhase.Cooldown, FourSepulchersCycle.PhaseAt(55, custom));
    }
}