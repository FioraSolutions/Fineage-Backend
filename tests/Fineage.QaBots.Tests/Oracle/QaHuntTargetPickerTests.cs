using Fineage.QaBots.Oracle;
using Xunit;

namespace Fineage.QaBots.Tests.Oracle;

public sealed class QaHuntTargetPickerTests
{
    [Fact]
    public void Elven_starting_allows_red_keltir_20534_for_level_6()
    {
        var ground = HuntingGroundSelector.Require("elven_starting");
        HashSet<int> allowed = QaHuntTargetPicker.AllowedMobTemplates(ground, playerLevel: 6);
        Assert.Contains(20534, allowed);
        Assert.Contains(20469, allowed);
    }

    [Fact]
    public void Gremlin_18342_not_in_elven_starting_allowed_set_at_level_6()
    {
        var ground = HuntingGroundSelector.Require("elven_starting");
        HashSet<int> allowed = QaHuntTargetPicker.AllowedMobTemplates(ground, playerLevel: 6);
        Assert.DoesNotContain(18342, allowed);
    }
}