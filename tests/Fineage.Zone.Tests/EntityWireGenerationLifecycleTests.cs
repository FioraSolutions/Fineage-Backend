using Fineage.Net.Contract;
using Fineage.Zone.Combat;
using Fineage.Zone.Net;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class EntityWireGenerationLifecycleTests
{
    [Fact]
    public async Task Relog_userinfo_and_enter_spawn_share_auth_generation()
    {
        using var bench = new WorldBench(LoadTestCombatSettings.Disabled);
        var player = await bench.EnterAsync();
        uint first = player.Player.WireGeneration;
        await bench.World.LeaveAsync(player.Session, CancellationToken.None);

        var relog = ZoneHandoffTestKit.NewRelogSession(player, bench.Now());
        Assert.True(await bench.World.TryEnterAsync(relog, CancellationToken.None));
        Assert.True(bench.World.TryGetLivePlayer(relog, out var entity));
        uint second = entity.WireGeneration;
        Assert.Equal(first + 1, second);

        var selfId = EntityId.FromObjectId(relog.ObjectId, second);
        var userInfo = bench.World.BuildUserInfo(entity);
        var spawn = NetEnterWorldProjector.FromEntityCore(entity, selfId, bench.Now().ToUnixTimeMilliseconds()).Spawn;
        Assert.Equal(second, userInfo.WireGeneration);
        Assert.Equal(second, spawn.EntityGeneration);
    }

    [Fact]
    public async Task Aoi_leave_and_reenter_keeps_same_wire_generation()
    {
        using var bench = new WorldBench(LoadTestCombatSettings.Disabled);
        var observer = await bench.EnterAsync(clearRecorder: false);
        var mob = bench.World.SpawnMonsterAt(20001, observer.Player.X + 80, observer.Player.Y, observer.Player.Z);
        uint genAtSpawn = mob.WireGeneration;

        await bench.World.TryMoveAsync(observer.Session, observer.Player.X - 200, observer.Player.Y, observer.Player.Z, CancellationToken.None);
        await bench.World.TryMoveAsync(observer.Session, mob.X - 5, mob.Y, mob.Z, CancellationToken.None);
        Assert.True(bench.World.TryGetEntityById(mob.ObjectId, out var afterAoi));
        Assert.Equal(genAtSpawn, afterAoi.WireGeneration);
    }
}