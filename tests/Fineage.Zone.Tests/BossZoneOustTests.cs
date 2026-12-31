using Fineage.Zone.Geo.ZoneTypes;
using Fineage.Zone.Tests;
using Xunit;

namespace Fineage.Zone.Tests;

[Trait("Category", "Integration")]
public sealed class BossZoneOustTests
{
    const int ValakasZoneId = 110010;
    const int BaiumZoneId = 110002;
    const int FrintezzaZoneId = 110012;

    static readonly (int X, int Y, int Z) ValakasInside = (200918, -126815, 1428);
    static readonly (int X, int Y, int Z) HallOfFlames = (183813, -115157, -3303);
    static readonly (int X, int Y, int Z) Fire2Waypoint = (190000, -115000, -1500);
    static readonly (int X, int Y, int Z) BaiumInside = (114077, 15882, 10078);
    static readonly (int X, int Y, int Z) FrintezzaInside = (174102, -76039, -5105);
    [Fact]
    public async Task BossZone_ousts_uninvited_player_to_nearest_town_when_no_oust_coords()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync();
        int beforeX = player.X;
        kit.World.TeleportPlayer(session, ValakasInside.X, ValakasInside.Y, ValakasInside.Z);
        Assert.True((player.X - ValakasInside.X) * (player.X - ValakasInside.X)
            + (player.Y - ValakasInside.Y) * (player.Y - ValakasInside.Y) > 500_000);
        Assert.NotEqual(beforeX, player.X);
    }

    [Fact]
    public async Task BossZone_allow_before_relocate_lets_player_stay_in_valakas_lair()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync();
        kit.World.BossZoneAllowPlayerEntry(ValakasZoneId, player, durationSeconds: 30);
        kit.World.TeleportPlayer(session, ValakasInside.X, ValakasInside.Y, ValakasInside.Z);
        Assert.Equal(ValakasInside.X, player.X);
        Assert.Equal(ValakasInside.Y, player.Y);
    }

    [Fact]
    public async Task BossZone_valakas_route_after_volcano_allow_without_reoust()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync();
        var rules = ZoneTypeRegistry.SharedDefault.Profile<BossZoneProfile>();
        Assert.NotNull(rules.FindAt(HallOfFlames.X, HallOfFlames.Y, HallOfFlames.Z));

        kit.World.TeleportPlayer(session, HallOfFlames.X, HallOfFlames.Y, HallOfFlames.Z);
        Assert.True(Math.Abs(player.X - HallOfFlames.X) > 5000, "hall inside Fire 1 ousts without allow (aCis has no allowPlayerEntry for fire zones)");

        kit.World.BossZoneAllowPlayerEntry(ValakasZoneId, player, durationSeconds: 30);
        kit.World.TeleportPlayer(session, ValakasInside.X, ValakasInside.Y, ValakasInside.Z);
        Assert.Equal(ValakasInside.X, player.X);

        kit.World.TeleportPlayer(session, Fire2Waypoint.X, Fire2Waypoint.Y, Fire2Waypoint.Z);
        Assert.Equal(Fire2Waypoint.X, player.X);
    }

    [Fact]
    public async Task BossZone_baium_vortex_allow_matches_grand_boss_teleporters()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync();
        kit.World.BossZoneAllowPlayerEntry(BaiumZoneId, player, durationSeconds: 30);
        kit.World.TeleportPlayer(session, BaiumInside.X, BaiumInside.Y, BaiumInside.Z);
        Assert.Equal(BaiumInside.X, player.X);
    }

    [Fact]
    public async Task BossZone_open_queen_ant_zone_admits_without_allow()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var rules = ZoneTypeRegistry.SharedDefault.Profile<BossZoneProfile>();
        if (!rules.TryGet(110017, out var qa))
            return;
        var (session, player) = await kit.EnterAsync();
        int x = qa.Shape.Nodes[0].X;
        int y = qa.Shape.Nodes[0].Y;
        int z = (qa.Shape.MinZ + qa.Shape.MaxZ) / 2;
        kit.World.TeleportPlayer(session, x, y, z);
        Assert.Equal(x, player.X);
    }

    [Fact]
    public async Task BossZone_frintezza_allow_keeps_member_inside()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync();
        kit.World.BossZoneAllowPlayerEntry(FrintezzaZoneId, player, durationSeconds: 30);
        kit.World.TeleportPlayer(session, FrintezzaInside.X, FrintezzaInside.Y, FrintezzaInside.Z);
        Assert.Equal(FrintezzaInside.X, player.X);
    }
}