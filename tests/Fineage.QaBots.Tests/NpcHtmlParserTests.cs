using Fineage.QaBots.Sdk;
using Xunit;

namespace Fineage.QaBots.Tests;

public sealed class NpcHtmlParserTests
{
    [Fact]
    public void Parses_script_bypass_links_from_server_html()
    {
        const string html = """
            <html><body>Roien:<br>
            <a action="bypass Script Q00101_SwordOfSolidarity 30008-02a.htm">Ask about the Sword of Solidarity</a>
            </body></html>
            """;

        var links = QaNpcHtml.Links(html);
        Assert.Single(links);
        Assert.Contains("Sword of Solidarity", links[0].Label, StringComparison.Ordinal);
        Assert.Equal("Script Q00101_SwordOfSolidarity 30008-02a.htm", links[0].BypassCommand);
    }

    [Fact]
    public void Parses_quest_event_links()
    {
        const string html =
            """<a action="quest_event:999:30008_02">"I brought the recommendation"</a>""";
        var links = QaNpcHtml.Links(html);
        Assert.Single(links);
        Assert.Equal("quest_event:999:30008_02", links[0].BypassCommand);
    }

    [Fact]
    public void Parses_quest_talk_links_from_quest_list_html()
    {
        const string html =
            """<a action="quest_talk:101">Sword of Solidarity</a>""";
        var links = QaNpcHtml.Links(html);
        Assert.Single(links);
        Assert.Equal("quest_talk:101", links[0].BypassCommand);
    }

    [Fact]
    public void Parses_h_prefixed_npc_bypass()
    {
        const string html =
            """<a action="bypass -h npc_%objectId%_Chat 1">Teleport</a>""";
        var links = QaNpcHtml.Links(html);
        Assert.Single(links);
        Assert.Equal("Chat 1", links[0].BypassCommand);
    }

    [Fact]
    public void Merchant_30004_html_yields_Buy_3000400_bypass()
    {
        string htmlPath = Path.Combine(
            RepoRoot(),
            "data",
            "html",
            "merchant",
            "30004.htm");
        string html = File.ReadAllText(htmlPath);
        var links = QaNpcHtml.Links(html);
        Assert.True(
            QaMerchantDialog.TryPickBuyLink(links, preferredListId: 14, out var link, out int wireListId));
        Assert.Equal("Buy 3000400", link.BypassCommand);
        Assert.Equal(3000400, wireListId);
    }

    [Fact]
    public void TryPickBuyLink_prefers_matching_list_id_when_present()
    {
        var links = new[]
        {
            new QaHtmlLink("Sell", "Sell"),
            new QaHtmlLink("Buy A", "Buy 7"),
            new QaHtmlLink("Buy B", "Buy 3000400"),
        };
        Assert.True(QaMerchantDialog.TryPickBuyLink(links, 7, out var link, out int wire));
        Assert.Equal("Buy 7", link.BypassCommand);
        Assert.Equal(7, wire);
    }

    static string RepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        for (int i = 0; i < 10 && dir != null; i++)
        {
            if (Directory.Exists(Path.Combine(dir, "data", "html", "merchant")))
                return dir;
            dir = Directory.GetParent(dir)?.FullName;
        }

        throw new DirectoryNotFoundException("repo root");
    }
}