using Fineage.QaBots.Panel.Host;
using Xunit;

namespace Fineage.QaBots.Panel.Tests;

public sealed class PanelProjectSmokeTests
{
    [Fact]
    public void Embedded_ui_contains_dashboard_marker()
    {
        string html = QaPanelUi.BuildHtml(loopbackAuthOptional: false);
        Assert.Contains("Fineage QA Bots", html, StringComparison.Ordinal);
        Assert.Contains("Stuck map", html, StringComparison.Ordinal);
    }
}