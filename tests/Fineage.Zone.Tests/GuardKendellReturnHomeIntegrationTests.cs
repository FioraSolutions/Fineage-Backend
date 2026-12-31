using Fineage.Zone.Geo;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Fineage.Zone.Simulation;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Fineage#3185 PR A: Sentinel Kendell returns to spawn after an off-post PK chase position (real 21_19 geo).
/// </summary>
[Trait("Category", "Integration")]
public sealed class GuardKendellReturnHomeIntegrationTests
{
    const int KendellObjectId = 60_458;
    const int KendellX = 47_595;
    const int KendellY = 51_569;
    const int KendellZ = -2_992;
    const int OffPostX = 47_200;
    const int OffPostY = 51_800;

    readonly GeoEngine _geo;

    public GuardKendellReturnHomeIntegrationTests()
    {
        string? dir = GeoEngineTests.FindGeoDir();
        Assert.False(string.IsNullOrEmpty(dir));
        Assert.True(File.Exists(Path.Combine(dir!, "21_19.l2j")), "21_19.l2j is required in CI");
        _geo = GeoEngine.LoadDirectory(dir!);
    }

    static SpawnCatalog KendellMap()
    {
        var village = SpawnCatalog.LoadDefault().GetMap("elven_village");
        var kendell = village.Npcs.Single(n => n.NpcId == 30_218);
        return SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["kendell_return"] = new("kendell_return", true, [kendell]),
        });
    }

    sealed class MutableClock
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.FromUnixTimeMilliseconds(1_900_000_000_000);
    }

    [Fact]
    public void Kendell_returns_to_spawn_from_NW_stairs_after_pk_fight()
    {
        var clock = new MutableClock();
        var bench = new WorldBench(
            LoadTestCombatSettings.Disabled,
            spawns: KendellMap(),
            mapId: "kendell_return",
            geo: _geo,
            clock: () => clock.Now);

        var world = bench.World;
        Assert.True(world.TryGetEntityById(KendellObjectId, out var guard));
        Assert.Equal(KendellX, guard.HomeX);
        Assert.Equal(KendellY, guard.HomeY);

        guard.X = OffPostX;
        guard.Y = OffPostY;
        guard.Z = KendellZ;

        world.NpcReturnHome(guard, clock.Now.ToUnixTimeMilliseconds());

        for (int i = 0; i < 2_000 && !world.AtHome(guard); i++)
        {
            clock.Now = clock.Now.AddMilliseconds(ZoneSimulationSettings.StepMilliseconds);
            world.RunSimulationStep();
        }

        Assert.True(world.AtHome(guard), $"guard stuck at {guard.X},{guard.Y},{guard.Z}");
        Assert.False(guard.ReturningHome);
        Assert.False(guard.MoveActive);
    }
}