using Fineage.Zone.Geo;
using Fineage.Zone.Spawns;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// FioraSolutions/Fineage#3281 — Grand Master Bitz (30026) spawn parity vs Mobius CT 0 Interlude
/// <c>TalkingIsland/TalkingIslandNPCs.xml</c> (aCis Interlude C6 retail coords). Fighter Guild
/// neighbors share the same datapack Z; geodata marks Bitz's cell partial NSWE (pillar corner).
/// </summary>
public sealed class GrandMasterBitzSpawnTests
{
    const int BitzNpcId = 30_026;
    const int BitzObjectId = 60_036;

    // Mobius CT 0 Interlude TalkingIsland/TalkingIslandNPCs.xml (+ pinned Mobius cache in CI docs).
    const int BitzX = -83_326, BitzY = 242_964, BitzZ = -3_720, BitzHeading = 55_344;

    // Same file: adjacent Fighter Guild masters (no systematic XY offset vs Bitz).
    const int GwinterNpcId = 30_027;
    static readonly (int X, int Y, int Z) Gwinter = (-83_020, 242_553, -3_720);

    [Fact]
    public void Ti_village_row_matches_mobius_ct0_interlude_spawn()
    {
        var map = SpawnCatalog.LoadDefault().GetMap("ti_village");
        Assert.True(map.Enabled);

        var bitz = Assert.Single(map.Npcs, row => row.NpcId == BitzNpcId);
        Assert.Equal(BitzObjectId, bitz.ObjectId);
        Assert.Equal((BitzX, BitzY, BitzZ), (bitz.X, bitz.Y, bitz.Z));
        Assert.Equal(BitzHeading, bitz.Heading);
        Assert.Equal(60, bitz.RespawnDelaySeconds);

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
    public void When_17_25_geodata_present_bitz_resolves_z_like_guild_neighbors()
    {
        string? dir = GeoEngineTests.FindGeoDir();
        if (dir == null || !File.Exists(Path.Combine(dir, "17_25.l2j")))
            return;

        var geo = GeoEngine.LoadDirectory(dir);
        int bitzResolved = geo.ResolveSpawnZ(BitzX, BitzY, BitzZ);
        int gwinterResolved = geo.ResolveSpawnZ(Gwinter.X, Gwinter.Y, Gwinter.Z);

        Assert.InRange(bitzResolved, BitzZ - 20, BitzZ + 20);
        Assert.Equal(gwinterResolved, bitzResolved);

        // Bitz sits on the pillar-corner cell (NSWE missing South); neighbors are fully open.
        geo.MoveCheck(BitzX, BitzY, bitzResolved, BitzX, BitzY + CellSize, bitzResolved, out bool bitzSouthBlocked);
        geo.MoveCheck(Gwinter.X, Gwinter.Y, gwinterResolved, Gwinter.X, Gwinter.Y + CellSize, gwinterResolved,
            out bool gwinterSouthBlocked);
        Assert.True(bitzSouthBlocked, "17_25 geodata blocks south from the retail Bitz tile (pillar corner).");
        Assert.False(gwinterSouthBlocked, "adjacent Gwinter tile should stay walkable south.");
    }

    const int CellSize = GeoEngine.CellSize;
}