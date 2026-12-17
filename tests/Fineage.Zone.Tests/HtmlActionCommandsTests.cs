using Fineage.Zone.NpcHtml;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>Parity with Fineage Unity <c>NetBypass.Normalize</c> (tools/client-domain.Tests/NetBypassTests.cs).</summary>
public sealed class HtmlActionCommandsTests
{
    [Theory]
    [InlineData("bypass -h npc_61000_Chat 1", "Chat 1")]
    [InlineData("bypass -h npc_11_Buy 3000100", "Buy 3000100")]
    [InlineData("  bypass   npc_11_Sell  ", "Sell")]
    [InlineData("link teleporter/30006-1.htm", "link teleporter/30006-1.htm")]
    public void Canonicalize_matches_unity_net_bypass_normalize(string raw, string expected) =>
        Assert.Equal(expected, HtmlActionCommands.Canonicalize(raw));

    [Fact]
    public void Canonicalize_empty_input_returns_empty() =>
        Assert.Equal("", HtmlActionCommands.Canonicalize(null));
}