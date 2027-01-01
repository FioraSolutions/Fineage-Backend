using Fineage.QaBots.Motors;
using Xunit;

namespace Fineage.QaBots.Tests.Motors;

public sealed class MotorGeometrySegmentTests
{
    [Fact]
    public void Step_toward_caps_segment_length()
    {
        var (x, y) = MotorGeometry.StepToward(-88936, 249160, -71338, 258271, MotorGeometry.MaxMoveSegment2d);
        int dist = MotorGeometry.Distance2d(-88936, 249160, x, y);
        Assert.InRange(dist, MotorGeometry.MaxMoveSegment2d - 4, MotorGeometry.MaxMoveSegment2d + 4);
        Assert.NotEqual((-71338, 258271), (x, y));
    }
}