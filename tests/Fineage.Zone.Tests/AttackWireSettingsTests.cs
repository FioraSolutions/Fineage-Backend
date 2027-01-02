using Fineage.Zone;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class AttackWireSettingsTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("false", false)]
    [InlineData("0", false)]
    [InlineData("true", true)]
    [InlineData("TRUE", true)]
    [InlineData("1", true)]
    [InlineData("yes", true)]
    public void Parse_enable_flag(string? text, bool expected) =>
        Assert.Equal(expected, AttackWireSettings.ParseEnableFlag(text));
}