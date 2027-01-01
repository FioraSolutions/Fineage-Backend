using Fineage.Zone.Movement;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class MovementGeoPolicyTests
{
    [Theory]
    [InlineData(100, 60, true)]
    [InlineData(100, 69, true)]
    [InlineData(100, 70, false)]
    [InlineData(3000, 2100, false)]
    public void ShouldQueueGeoPath_matches_acis_clip_loss_gate(double original, double clipped, bool expect)
    {
        Assert.Equal(expect, MovementGeoPolicy.ShouldQueueGeoPath(original, clipped));
    }

    [Fact]
    public void ClampLeg2D_scales_XY_and_Z_at_700_planar_units()
    {
        int cx = 0, cy = 0, cz = 10;
        int dx = 2000, dy = 0, dz = -100;
        MovementGeoPolicy.ClampLeg2D(cx, cy, cz, ref dx, ref dy, ref dz);
        Assert.Equal(700, dx);
        Assert.Equal(0, dy);
        Assert.Equal(-28, dz);
        Assert.Equal(700, MovementGeoPolicy.PlanarDistance(cx, cy, dx, dy), 3);
    }
}