using Fineage.QaBots.Motors;
using Xunit;

namespace Fineage.QaBots.Tests.Motors;

public sealed class StarterTempleMageExitTests
{
    [Fact]
    public void Mage_exit_polyline_uses_spawn_backed_coords_not_peace_corner_ping_pong()
    {
        Assert.DoesNotContain(
            StarterTempleExits.TalkingIslandMageStarterExit,
            w => w.X == -89005 && w.Y == 249980);

        Assert.Contains(
            StarterTempleExits.TalkingIslandMageStarterExit,
            w => w.X == -88576 && w.Y == 248162);
        Assert.Contains(
            StarterTempleExits.TalkingIslandMageToVillageExit,
            w => w.X == -71300 && w.Y == 259500);
    }

    [Fact]
    public void Mage_in_school_resolves_short_exit_toward_spawn_backed_outskirts_anchor()
    {
        int destX = -86706;
        int destY = 252106;
        int destZ = -3716;
        var waypoints = StarterTempleExits.ResolveApproachWaypoints(
            -89005,
            249980,
            -3340,
            destX,
            destY,
            destZ);

        Assert.DoesNotContain(waypoints, w => w.X == -89005 && w.Y == 249980);
        Assert.Equal(2, waypoints.Count);
        Assert.Equal(-86706, waypoints[^1].X);
        Assert.Equal(252106, waypoints[^1].Y);
    }
}