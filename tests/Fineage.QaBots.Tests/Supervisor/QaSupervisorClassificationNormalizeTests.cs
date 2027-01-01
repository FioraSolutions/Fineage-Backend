using Fineage.QaBots.Supervisor;
using Xunit;

namespace Fineage.QaBots.Tests.Supervisor;

public sealed class QaSupervisorClassificationNormalizeTests
{
    [Fact]
    public void Unknown_classification_maps_to_inconclusive()
    {
        Assert.Equal(QaSupervisorClassifications.Inconclusive, QaSupervisorClassifications.TryNormalize("surprise_value"));
    }

    [Fact]
    public void Likely_flake_is_accepted()
    {
        Assert.Equal(QaSupervisorClassifications.LikelyFlake, QaSupervisorClassifications.TryNormalize("likely_flake"));
    }
}