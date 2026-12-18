using Fineage.Security.Behavior;
using Xunit;

namespace Fineage.Security.Behavior.Tests;

public sealed class BehavioralObserveOnlyGuardTests
{
    [Fact]
    public void Exported_surface_has_no_enforcement_types()
    {
        Assert.True(BehavioralObserveOnlyGuard.AssemblyIsObserveOnly());
    }
}