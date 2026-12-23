using Fineage.Zone.Interest;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary><see cref="IAoi.CanSee"/> must agree exactly with <see cref="IAoi.GetVisible"/> for every implementation.</summary>
public sealed class AoiCanSeeTests
{
    static void AssertCanSeeMatchesGetVisible(IAoi aoi, IReadOnlyList<int> ids)
    {
        foreach (int observer in ids)
        {
            var visible = aoi.GetVisible(observer);
            Assert.DoesNotContain(observer, visible);
            foreach (int target in ids)
            {
                bool expect = target != observer && visible.Contains(target);
                Assert.Equal(expect, aoi.CanSee(observer, target));
            }
        }

        Assert.False(aoi.CanSee(99_999, ids[0]));
        Assert.False(aoi.CanSee(ids[0], 99_999));
        Assert.False(aoi.CanSee(ids[0], ids[0]));
    }

    [Fact]
    public void GridAoi_CanSee_matches_GetVisible_across_cells_and_boundaries()
    {
        var aoi = new GridAoi(1000);
        aoi.Enter(1, 0, 0);
        aoi.Enter(2, 500, 0);
        aoi.Enter(3, 999, 999);
        aoi.Enter(4, 3500, 0);
        aoi.Enter(5, -1, -1);

        AssertCanSeeMatchesGetVisible(aoi, [1, 2, 3, 4, 5]);
    }

    [Fact]
    public void RangeAoi_CanSee_matches_GetVisible_including_range_edge()
    {
        var aoi = new RangeAoi(100);
        aoi.Enter(1, 0, 0);
        aoi.Enter(2, 100, 0);
        aoi.Enter(3, 101, 0);
        aoi.Enter(4, 70, 70);

        AssertCanSeeMatchesGetVisible(aoi, [1, 2, 3, 4]);
    }

    [Fact]
    public void SingleCellAoi_CanSee_matches_GetVisible()
    {
        var aoi = new SingleCellAoi();
        aoi.Enter(1, 0, 0);
        aoi.Enter(2, 90_000, 90_000);
        aoi.Enter(3, -40_000, 12_000);

        AssertCanSeeMatchesGetVisible(aoi, [1, 2, 3]);
    }

    [Fact]
    public void RelocationTrackingAoi_CanSee_delegates_to_inner()
    {
        var inner = new GridAoi(512);
        var aoi = new RelocationTrackingAoi(inner, _ => { });
        aoi.Enter(10, 0, 0);
        aoi.Enter(11, 400, 0);
        aoi.Enter(12, 2000, 0);

        AssertCanSeeMatchesGetVisible(aoi, [10, 11, 12]);
    }
}