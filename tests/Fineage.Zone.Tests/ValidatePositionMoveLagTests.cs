using Fineage.Zone.Net;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Client ValidatePosition heartbeat is 1.2s (<c>PlayerPositionSender.Interval</c>). The lag
/// allowance while MoveActive must cover that window or long runs rubber-band every tick.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ValidatePositionMoveLagTests
{
    static async Task<(NetTestKit Kit, ZoneSession Session, ZoneEntity Player)> EnterMovingAsync()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync(classId: 0, race: 0);
        var (bridge, _) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge; // without a bridge TryMove snaps instantly (no timed MoveActive)
        return (kit, session, player);
    }

    [Fact]
    public async Task Mid_run_client_one_heartbeat_behind_is_not_corrected()
    {
        var (kit, session, player) = await EnterMovingAsync();
        int startX = player.X;
        int startY = player.Y;
        int startZ = player.Z;
        int destX = startX + 600;

        Assert.Null(await kit.World.TryMoveAsync(session, destX, startY, startZ, CancellationToken.None));
        Assert.True(player.MoveActive);

        // Advance the server almost a full client heartbeat.
        kit.Now = kit.Now.AddSeconds(1.0);
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
        Assert.True(player.MoveActive);
        Assert.InRange(player.X, startX + 1, destX - 1);

        // Client report from ~1.0s ago along the same leg (matches heartbeat lag, not bogus XY).
        float speed = player.RunSpeed;
        int laggedX = startX + (int)Math.Round(speed * 0.05); // barely off the start, well within 1.2s*speed
        Assert.False(
            kit.World.ValidateClientPosition(session, laggedX, startY, player.Z, out int dxy, out _),
            $"heartbeat-lag report should be within allowXy; dxy={dxy} server=({player.X},{player.Y}) client=({laggedX},{startY})");
    }

    [Fact]
    public async Task Mid_run_client_far_off_path_is_still_corrected()
    {
        var (kit, session, player) = await EnterMovingAsync();
        Assert.Null(await kit.World.TryMoveAsync(session, player.X + 600, player.Y, player.Z, CancellationToken.None));
        Assert.True(player.MoveActive);
        kit.Now = kit.Now.AddSeconds(0.5);
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);

        Assert.True(
            kit.World.ValidateClientPosition(session, player.X + 5000, player.Y + 5000, player.Z, out _, out _),
            "far off-path reports must still rubber-band");
    }
}
