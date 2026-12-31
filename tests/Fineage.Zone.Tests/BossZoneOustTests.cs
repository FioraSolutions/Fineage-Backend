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
    public async Task Valakas_full_route_klein_hall_fire_path_to_lair_without_unwanted_oust()
    {
        var rules = ZoneTypeRegistry.SharedDefault.Profile<BossZoneProfile>();
        Assert.False(rules.TryGet(110004, out _), "Fire 1 disabled: pin has InvadeTime with no allowPlayerEntry for 110004/110005");
        Assert.False(rules.TryGet(110005, out _));

        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync();
        int startX = player.X;

        kit.World.TeleportPlayer(session, HallOfFlames.X, HallOfFlames.Y, HallOfFlames.Z);
        Assert.Equal(HallOfFlames.X, player.X);
        Assert.Equal(HallOfFlames.Y, player.Y);

        kit.World.TeleportPlayer(session, Fire2Waypoint.X, Fire2Waypoint.Y, Fire2Waypoint.Z);
        Assert.Equal(Fire2Waypoint.X, player.X);

        kit.World.BossZoneAllowPlayerEntry(ValakasZoneId, player, durationSeconds: 30);
        kit.World.TeleportPlayer(session, ValakasInside.X, ValakasInside.Y, ValakasInside.Z);
        Assert.Equal(ValakasInside.X, player.X);
        Assert.NotEqual(startX, player.X);
    }

    [Fact]
    public async Task BossZone_fire1_polygon_ousts_when_zone_enabled()
    {
        var hall = HallOfFlames;
        string json = $$"""
            {"zones":[{"type":"BossZone","name":"Fire 1 test","shape":"NPoly","minZ":-3326,"maxZ":-1326,
            "nodes":[[183373,-117179],[184098,-116718],[184137,-115290],[183970,-115002],[183673,-114982],[182400,-115593],[182338,-116737]],
            "stats":{"InvadeTime":"1800000"},"id":110004}]}
            """;
        var registry = ZoneTypeRegistry.Parse(json, "test-fire1-only.json");
        Assert.Equal(1, registry.CountOf("BossZone"));

        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync();
        kit.World.ZoneRules = registry;
        kit.World.TeleportPlayer(session, hall.X, hall.Y, hall.Z);
        Assert.True(Math.Abs(player.X - hall.X) > 5000, "hall inside enabled Fire 1 must oust without allow (aCis GrandBossTeleporters has no allow for 110004)");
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