using Fineage.Game;
using Fineage.Zone.Combat;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// [agent 1] The distance a player swing is accepted at, in uu and in metres (52.5 uu = 1 m), against a Gremlin
/// (collision radius 10, data/npcs.json) for the weapons a tester actually holds. Playtest 2026-11-29: "the bow
/// range is huge" was item 1307 "Bow" (Mobius "A temporary item for Kamex", attack_range 5000 = 95.6 m); an ordinary
/// bow reaches 519 uu = 9.9 m and a sword 59 uu = 1.1 m. The same numbers are written to the combat.swing trace
/// (dist / reach / weaponRange).
/// </summary>
public sealed class SwingReachInMetersTests
{
    const double UuPerMetre = 52.5;
    const int GremlinCollision = 10;

    static double Metres(int uu) => uu / UuPerMetre;

    [Theory]
    [InlineData(1, 59, 1.12)]      // Short Sword: 40 + 9 + 10
    [InlineData(14, 519, 9.89)]    // Bow: 500 + 9 + 10
    [InlineData(1307, 5019, 95.6)] // Kamex test bow: 5000 + 9 + 10
    public void Reach_against_a_gremlin_in_uu_and_metres(int itemId, int expectedReachUu, double expectedMetres)
    {
        var game = GameData.LoadDefault();
        Assert.True(game.Items.TryGet(itemId, out var item) && item != null, "item " + itemId);
        int reach = ZoneCombat.PlayerAttackReach(item!.AttackRange, GremlinCollision);
        Assert.Equal(expectedReachUu, reach);
        Assert.Equal(expectedMetres, Metres(reach), 1);
    }

    [Fact]
    public void Only_the_kamex_test_bow_reaches_further_than_an_ordinary_bow()
    {
        var game = GameData.LoadDefault();
        var longer = game.Items.Templates
            .Where(t => t.Kind == ItemKind.Weapon && t.WeaponType == WeaponType.Bow && t.AttackRange > 500)
            .Select(t => t.Id)
            .ToList();
        Assert.Equal(new[] { 1307 }, longer);
    }
}
