using Fineage.Zone;
using Fineage.Zone.Geo;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

using Fineage.Net.Host;

namespace Fineage.Zone.Tests;

/// <summary>
/// FioraSolutions/Fineage#3281 — Grand Master Bitz (30026) in Talking Island Fighters Guild.
/// Mobius CT 0 Interlude retail <c>(-83326, 242964, -3720)</c> clips the client interior column
/// <c>interior_B_111</c> (center ~<c>(-83317, 243030)</c>); datapack XY is nudged south on open floor.
/// </summary>
public sealed class GrandMasterBitzSpawnTests
{
    const int BitzNpcId = 30_026;
    const int BitzObjectId = 60_036;

    const int BitzX = -83_326, BitzY = 242_900, BitzZ = -3_720, BitzHeading = 55_344;

    // Mobius retail (documented exception baseline for #3281).
    const int MobiusRetailY = 242_964;

    // Client audit: interior_B_S.interior_B_111 column footprint (Fineage PR #3316).
    const int ColumnCenterX = -83_317, ColumnCenterY = 243_030;
    const int MinColumnClearanceUu = 120;

    const int GwinterNpcId = 30_027;
    static readonly (int X, int Y, int Z) Gwinter = (-83_020, 242_553, -3_720);

    [Fact]
    public void Ti_village_row_matches_fighters_guild_datapack_except_documented_xy_nudge()
    {
        var map = SpawnCatalog.LoadDefault().GetMap("ti_village");
        Assert.True(map.Enabled);

        var bitz = Assert.Single(map.Npcs, row => row.NpcId == BitzNpcId);
        Assert.Equal(BitzObjectId, bitz.ObjectId);
        Assert.Equal((BitzX, BitzY, BitzZ), (bitz.X, bitz.Y, bitz.Z));
        Assert.Equal(BitzHeading, bitz.Heading);
        Assert.Equal(60, bitz.RespawnDelaySeconds);

        Assert.Equal(BitzX, -83_326);
        Assert.InRange(BitzY, MobiusRetailY - 80, MobiusRetailY - 40);
        Assert.Single(SpawnCatalog.LoadDefault().Maps.Values.SelectMany(m => m.Npcs), row => row.NpcId == BitzNpcId);
    }

    [Fact]
    public void Fighter_guild_neighbors_use_the_same_datapack_z_without_xy_drift()
    {
        var map = SpawnCatalog.LoadDefault().GetMap("ti_village");
        var bitz = Assert.Single(map.Npcs, row => row.NpcId == BitzNpcId);
        var gwinter = Assert.Single(map.Npcs, row => row.NpcId == GwinterNpcId);
        Assert.Equal((Gwinter.X, Gwinter.Y, Gwinter.Z), (gwinter.X, gwinter.Y, gwinter.Z));
        Assert.Equal(bitz.Z, gwinter.Z);
    }

    [Fact]
    public void Horizontal_clearance_from_interior_column_meets_client_audit_minimum()
    {
        double dx = BitzX - ColumnCenterX;
        double dy = BitzY - ColumnCenterY;
        double horizontal = Math.Sqrt(dx * dx + dy * dy);
        Assert.True(horizontal >= MinColumnClearanceUu,
            $"Bitz spawn must stay >= {MinColumnClearanceUu} UU from column center ({ColumnCenterX}, {ColumnCenterY}); got {horizontal:F1}.");
    }

    [Fact]
    public void When_17_25_geodata_present_bitz_spawn_is_walkable_and_resolves_z_like_guild_neighbors()
    {
        string? dir = GeoEngineTests.FindGeoDir();
        if (dir == null || !File.Exists(Path.Combine(dir, "17_25.l2j")))
            return;

        var geo = GeoEngine.LoadDirectory(dir);
        int bitzResolved = geo.ResolveSpawnZ(BitzX, BitzY, BitzZ);
        int gwinterResolved = geo.ResolveSpawnZ(Gwinter.X, Gwinter.Y, Gwinter.Z);

        Assert.InRange(bitzResolved, BitzZ - 20, BitzZ + 20);
        Assert.Equal(gwinterResolved, bitzResolved);

        foreach (var (dx, dy) in new (int dx, int dy)[] { (0, CellSize), (0, -CellSize), (CellSize, 0), (-CellSize, 0) })
        {
            geo.MoveCheck(BitzX, BitzY, bitzResolved, BitzX + dx, BitzY + dy, bitzResolved, out bool blocked);
            Assert.False(blocked, $"17_25 geodata must allow cardinal step ({dx},{dy}) from Bitz spawn after #3281 nudge.");
        }
    }

    const int CellSize = GeoEngine.CellSize;

    const int SmokeRoxxyObjectId = 50_010;
    const int SmokeBitzObjectId = 50_011;
    const int CedricHallSmokeAnchorX = TalkingIsland.SpawnX + 300;

    [Fact]
    public void Live_enabled_world_has_one_datapack_bitz_and_no_smoke_duplicates_at_cedric_hall()
    {
        var world = TestZoneWorld.Own(new ZoneWorld(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            expertisePenalty: true,
            trainerSpLearn: true,
            includeEnabledMaps: true,
            adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));

        var bitz = new List<ZoneEntity>();
        foreach (int objectId in world.NpcObjectIds)
        {
            Assert.True(world.TryGetEntityById(objectId, out var npc));
            if (npc.NpcId == BitzNpcId)
                bitz.Add(npc);
            Assert.False(objectId is SmokeRoxxyObjectId or SmokeBitzObjectId,
                "smoke quest duplicate object ids must not materialise when ti_village is live");
            if (npc.NpcId == BitzNpcId && npc.X == CedricHallSmokeAnchorX)
                Assert.Fail("Grand Master Bitz must not spawn at the Cedric training-hall smoke anchor.");
        }

        var live = Assert.Single(bitz);
        Assert.Equal(BitzObjectId, live.ObjectId);
        Assert.Equal((BitzX, BitzY, BitzZ), (live.X, live.Y, live.Z));
    }
}