using Fineage.QaBots.Panel.Host;
using Xunit;

namespace Fineage.QaBots.Panel.Tests;

public sealed class PanelProjectSmokeTests
{
    [Fact]
    public void Embedded_ui_contains_dashboard_marker()
    {
        Assert.Contains("Fineage QA Bots", QaPanelUi.BuildHtml(loopbackAuthOptional: false), StringComparison.Ordinal);
    }
}