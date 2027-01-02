using Fineage.Game.L10n;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class HtmlL10nMarkupTests
{
    [Fact]
    public void Bypass_actions_and_placeholders_are_extracted_in_sorted_order()
    {
        const string html = """
            <a action="bypass -h npc_%objectId%_Buy 1">x</a>
            <a action="bypass -h Quest Foo">y</a>
            %playername% %npcname%
            """;
        Assert.Equal(
            ["bypass -h Quest Foo", "bypass -h npc_%objectId%_Buy 1"],
            HtmlL10nMarkup.BypassActions(html));
        Assert.Equal(["%npcname%", "%objectId%", "%playername%"], HtmlL10nMarkup.PlaceholderTokens(html));
    }
}