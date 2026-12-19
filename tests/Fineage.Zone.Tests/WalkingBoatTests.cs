using Fineage.Zone.Boats;
using Fineage.Zone.Simulation;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class WalkingBoatTests
{
    [Fact]
    public void Walking_datapack_loads()
    {
        var routes = WalkingRouteCatalog.LoadDefault();
        Assert.True(routes.Count >= 10);
        var match = routes.Match(31356, -81920, 243892, -3714);
        Assert.NotNull(match);
        Assert.Equal("porter_remy", match!.Name);
    }

    [Fact]
    public void Boat_datapack_loads()
    {
        var boats = BoatCatalog.LoadDefault();
        Assert.Equal(5, boats.Count);
        Assert.NotNull(boats.Get(1));
    }

    /// <summary>Mobius WalkingManager: Folk route walkers are not in the think registry (#1362).</summary>
    [Fact]
    public void Folk_walking_route_npc_moves_along_waypoints()
    {
        const int objectId = 9_301_356;
        var spawns = SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["folk_walk"] = new("folk_walk", true,
            [
                new SpawnNpcDefinition(objectId, 31356, "Remy", -81920, 243892, -3714, 0,
                    Attackable: false, MaxHp: 1000, RunSpeed: 120f, WalkSpeed: 50f,
                    RespawnDelaySeconds: 60, RespawnRandomSeconds: 0, Title: "", NpcType: "Folk", Level: 70)
            ])
        });

        var clock = new MutableClock { Now = ManualSimulationDriver.FixedStartUtc };
        var world = TestZoneWorld.Own(new ZoneWorld(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            expertisePenalty: true,
            trainerSpLearn: true,
            spawnCatalog: spawns,
            activeMapId: "folk_walk",
            clock: () => clock.Now,
            adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));

        Assert.True(world.TryGetEntityById(objectId, out var npc));
        Assert.Equal("porter_remy", npc!.WalkingRouteName);
        Assert.Equal(0, world.ActiveSetCounts.Thinking);
        Assert.Equal(1, world.ActiveSetCounts.Walking);
        Assert.False((npc.ActiveSets & ActiveSets.Thinking) != 0);
        Assert.True((npc.ActiveSets & ActiveSets.Walking) != 0);

        int spawnX = npc.X;
        int spawnY = npc.Y;
        int idx0 = npc.WalkingPointIndex;

        var driver = new ManualSimulationDriver(world, clock);
        bool progressed = false;
        for (int i = 0; i < 80 && !progressed; i++)
        {
            driver.Step(1);
            Assert.True(world.TryGetEntityById(objectId, out npc));
            progressed = npc!.MoveActive
                || npc.X != spawnX
                || npc.Y != spawnY
                || npc.WalkingPointIndex != idx0;
        }

        Assert.True(progressed, "Folk walker should start route movement within simulation ticks.");
    }

}