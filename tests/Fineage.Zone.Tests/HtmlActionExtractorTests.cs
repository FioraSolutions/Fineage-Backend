using Fineage.Zone.NpcHtml;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Quest and tutorial HTML use bare <c>action="quest_*"</c> links (no <c>bypass</c> prefix). They must land in the
/// HTML-action cache or every quest click is refused with <c>html_action</c> (#1364).
/// </summary>
public sealed class HtmlActionExtractorTests
{
    [Fact]
    public void Bare_quest_talk_and_event_actions_are_extracted()
    {
        const string html =
            """
            <html><body>
            <a action="quest_talk:4">Long Live the Pa'agrio Lord</a><br>
            <a action="quest_event:4:30578-03">Say yes.</a>
            </body></html>
            """;
        var actions = HtmlActionExtractor.Extract(html);
        Assert.Contains("quest_talk:4", actions);
        Assert.Contains("quest_event:4:30578-03", actions);
    }

    [Theory]
    [InlineData("<a action=\"bypass -h Chat 1\">next</a>", "Chat 1")]
    [InlineData("<a action=\"bypass Script\">Quest</a>", "Script")]
    [InlineData("<a action=\"bypass npc_%objectId%_Buy 1\">buy</a>", "npc_%objectId%_Buy 1")]
    [InlineData("<a action=\"link common/crafting_01.htm\">craft</a>", "link common/crafting_01.htm")]
    public void Bypass_and_link_actions_still_extract(string snippet, string expected)
    {
        Assert.Contains(expected, HtmlActionExtractor.Extract(snippet));
    }

    [Fact]
    public void Traversing_link_action_is_skipped()
    {
        Assert.DoesNotContain("link ../x.htm", HtmlActionExtractor.Extract("<a action=\"link ../x.htm\">bad</a>"));
    }
}