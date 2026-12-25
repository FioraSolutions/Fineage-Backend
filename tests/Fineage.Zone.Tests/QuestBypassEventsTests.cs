using Fineage.Zone.NpcHtml;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class QuestBypassEventsTests
{
    [Theory]
    [InlineData("30957-02.htm", "30957-02")]
    [InlineData("30957-07.html", "30957-07")]
    [InlineData("accept", "accept")]
    public void NormalizeEvent_strips_page_suffix(string raw, string expected) =>
        Assert.Equal(expected, QuestBypassEvents.NormalizeEvent(raw));

    [Theory]
    [InlineData("Q00362_BardsMandolin", 362)]
    [InlineData("Q00999_T0Tutorial", 999)]
    [InlineData("FirstClassTransferTalk", 0)]
    public void TryParseMobiusQuestClass(string name, int expected)
    {
        Assert.Equal(expected > 0, QuestBypassEvents.TryParseMobiusQuestClass(name, out int id));
        if (expected > 0)
            Assert.Equal(expected, id);
    }

    [Fact]
    public void Mobius_script_wire_folds_to_quest_event_for_cache_validation()
    {
        Assert.True(QuestBypassEvents.TryMobiusClassWireToQuestEvent(
            "Script Q00362_BardsMandolin 30957-02.htm", out string wire));
        Assert.Equal("quest_event:362:30957-02", wire);
        Assert.Equal(wire, HtmlActionCommands.Canonicalize("bypass -h Script Q00362_BardsMandolin 30957-02.htm"));
    }

    [Fact]
    public void Quest_event_wire_normalizes_suffix_for_cache_validation()
    {
        const string raw = "quest_event:362:30957-02.htm";
        Assert.Equal("quest_event:362:30957-02", HtmlActionCommands.Canonicalize(raw));
        Assert.Equal("quest_event:362:30957-02", QuestBypassEvents.NormalizeQuestEventWire(raw));
    }
}