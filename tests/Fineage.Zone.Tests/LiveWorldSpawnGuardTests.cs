using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

using Fineage.Net.Host;

namespace Fineage.Zone.Tests;

/// <summary>
/// Guards that smoke, loadtest, and C#-bootstrapped fixture spawns never materialize on a default live host.
/// </summary>
public sealed class LiveWorldSpawnGuardTests
{
    [Fact]
    public void Opt_in_only_maps_ship_disabled_in_datapack()
    {
        var catalog = SpawnCatalog.LoadDefault();
        foreach (var (mapId, map) in catalog.Maps)
        {
            if (SpawnCatalog.IsOptInOnlyMap(mapId))
                Assert.False(map.Enabled, $"fixture map '{mapId}' must be disabled for live hosts");
        }
    }

    [Fact]
    public void Retail_maps_stay_enabled_except_opt_in_fixtures()
    {
        var catalog = SpawnCatalog.LoadDefault();
        foreach (var (mapId, map) in catalog.Maps)
        {
            if (SpawnCatalog.IsOptInOnlyMap(mapId))
                continue;
            Assert.True(map.Enabled, $"world map '{mapId}' must stay enabled");
        }
    }

    [Fact]
    public void Default_live_host_materializes_no_opt_in_or_bootstrap_fixture_npcs()
    {
        var catalog = SpawnCatalog.LoadDefault();
        var excluded = SpawnCatalog.OptInOnlySpawnObjectIds(catalog);

        var world = TestZoneWorld.Own(ZoneAoiSettings.CreateWorld(
            LoadTestCombatSettings.Disabled,
            expertisePenalty: true,
            trainerSpLearn: true,
            ZoneTestAdminPolicy.DefaultWorldGate));

        foreach (int objectId in world.NpcObjectIds)
        {
            Assert.False(excluded.Contains(objectId),
                $"live world spawned fixture object id {objectId}");
        }

        int bitzCount = world.NpcObjectIds.Count(id =>
        {
            Assert.True(world.TryGetEntityById(id, out var npc));
            return npc.NpcId == 30_026;
        });
        Assert.Equal(1, bitzCount);
    }
}