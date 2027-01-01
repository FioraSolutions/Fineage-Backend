using Fineage.QaBots;
using Fineage.QaBots.Scenarios;
using Fineage.QaBots.Sdk;
using Xunit;

namespace Fineage.QaBots.Tests;

public sealed class QaServerValidatorPanelResumeTests
{
    [Fact]
    public void Panel_resume_allows_level_above_expected()
    {
        var scenario = new QaScenario { Name = "panel-autonomous", ExpectedStartingLevel = 10 };
        var snap = new QaWorldSnapshot(
            1, 0, 0, 0, 100, 100, 0, 0, 15, 0, 0, 0, false, null,
            new QaEquippedSnapshot([], [], 0, 15), [], DateTimeOffset.UtcNow);
        var result = QaServerValidator.ValidateCharacterState(scenario, snap, allowPanelResumeAboveExpectedLevel: true);
        Assert.True(result.Ok, result.Detail);
    }

    [Fact]
    public void Ci_still_rejects_starting_level_mismatch()
    {
        var scenario = new QaScenario { Name = "smoke", ExpectedStartingLevel = 10 };
        var snap = new QaWorldSnapshot(
            1, 0, 0, 0, 100, 100, 0, 0, 11, 0, 0, 0, false, null,
            new QaEquippedSnapshot([], [], 0, 11), [], DateTimeOffset.UtcNow);
        var result = QaServerValidator.ValidateCharacterState(scenario, snap);
        Assert.False(result.Ok);
        Assert.Equal("starting_level_mismatch", result.FailureCode);
    }
}