using Fineage.Zone.Geo;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class ReturnHomeStateMachineTests
{
    readonly GeoEngine _geo;

    public ReturnHomeStateMachineTests()
    {
        string? dir = GeoEngineTests.FindGeoDir();
        Assert.False(string.IsNullOrEmpty(dir));
        Assert.True(File.Exists(Path.Combine(dir!, "21_19.l2j")));
        _geo = GeoEngine.LoadDirectory(dir!);
    }

    [Fact]
    public void At_home_uses_geo_layer_not_spawn_z_constant()
    {
        using var world = TestZoneWorld.Own(new ZoneWorld(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            expertisePenalty: true,
            trainerSpLearn: true,
            geo: _geo,
            adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));

        var npc = new ZoneEntity
        {
            Kind = ZoneEntityKind.Npc,
            ObjectId = 9_318_501,
            NpcId = 30_218,
            X = 47_595,
            Y = 51_569,
            Z = -2_992,
            HomeSet = true,
            HomeX = 47_595,
            HomeY = 51_569,
            HomeZ = -2_992,
            CurHp = 100,
            MaxHp = 100,
        };
        world.PlaceEntity(npc);
        Assert.True(world.AtHome(npc));

        int layer = _geo.GetHeight(npc.HomeX, npc.HomeY, npc.HomeZ);
        npc.Z = layer + 200;
        Assert.False(world.AtHome(npc));
        npc.Z = layer;
        Assert.True(world.AtHome(npc));
    }

    [Fact]
    public void New_aggro_target_clears_returning_home()
    {
        using var world = TestZoneWorld.Own(new ZoneWorld(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            expertisePenalty: true,
            trainerSpLearn: true,
            geo: _geo,
            adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));

        var npc = new ZoneEntity
        {
            Kind = ZoneEntityKind.Npc,
            ObjectId = 9_318_502,
            ReturningHome = true,
            ReturnHomeProgressDistSq = 10_000,
            HomeSet = true,
            CurHp = 100,
            MaxHp = 100,
        };
        world.PlaceEntity(npc);
        world.SetAggroTarget(npc, 42);
        Assert.False(npc.ReturningHome);
        Assert.Equal(0, npc.ReturnHomeProgressDistSq);
    }
}