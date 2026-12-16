using System.Text.RegularExpressions;
using Fineage.Game.Shops;
using Fineage.Protocol;
using Fineage.Zone.NpcHtml;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// #1324: merchant Buy/Sell bypasses in datapack HTML use <c>npc_%objectId%_</c> links; the Unity client sends
/// the verb with <see cref="BypassRequestMsg.NpcObjectId"/> (Mobius RequestBypassToServer). Without
/// <see cref="HtmlActionCommands.Canonicalize"/> on cache + validate (#1323), every such click is dropped as
/// <c>html_action</c> while bare <c>bypass Script</c> quest buttons still work.
/// </summary>
public sealed class MerchantShopBypassTests
{
    static readonly Regex ListId = new(
        @"^(?:Buy|Wear|Multisell|exc_multisell|Exchange)\s+(\d+)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    [Fact]
    public void Every_merchant_shop_link_has_a_handler_and_datapack_row()
    {
        var html = NpcHtmlCatalog.LoadDefault();
        var buyLists = BuyListCatalog.LoadDefault();
        var multisells = MultiSellCatalog.LoadDefault();
        var bypasses = BypassRegistry.CreateDefault(html);
        var broken = new List<string>();

        foreach (string relative in html.RelativePaths
                     .Where(p => p.StartsWith("merchant/", StringComparison.OrdinalIgnoreCase))
                     .OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            if (relative.Contains("-pk.", StringComparison.OrdinalIgnoreCase))
                continue;
            if (!TryParseNpcId(relative, out int npcId))
                continue;
            Assert.True(html.TryGet(relative, out string page));
            foreach (string raw in HtmlActionExtractor.Extract(page))
            {
                string action = MerchantDatapackAction(raw);
                if (action.Length == 0)
                    continue;
                string token = BypassCommands.Token(action);
                if (token.Equals("Sell", StringComparison.OrdinalIgnoreCase))
                {
                    if (bypasses.Find("Sell") == null)
                        broken.Add($"{relative}: no Sell handler");
                    continue;
                }

                if (!ListId.IsMatch(action))
                    continue;

                if (bypasses.Find(token) == null && bypasses.Find(action) == null)
                {
                    broken.Add($"{relative}: no handler for '{action}'");
                    continue;
                }

                int listId = int.Parse(ListId.Match(action).Groups[1].Value);
                if (token.Equals("Buy", StringComparison.OrdinalIgnoreCase) ||
                    token.Equals("Wear", StringComparison.OrdinalIgnoreCase))
                {
                    if (!buyLists.TryGet(listId, out var list) || !list.Allows(npcId))
                        broken.Add($"{relative}: buylist {listId} missing or does not allow npc {npcId}");
                }
                else if (!multisells.TryGet(listId, out var multi) || !multi.Allows(npcId))
                {
                    broken.Add($"{relative}: multisell {listId} missing or does not allow npc {npcId}");
                }
            }
        }

        Assert.True(broken.Count == 0, string.Join('\n', broken));
    }

    /// <summary>One merchant per starting race: client-wire bypass (verb + packet NpcObjectId) must open the shop.</summary>
    [Theory]
    [InlineData(70135, 30135, "Buy 3013500", "DARK_ELF")] // Dark Elven Village
    [InlineData(70147, 30147, "Buy 3014700", "ELF")]
    [InlineData(70301, 30001, "Buy 3000100", "HUMAN")] // Talking Island
    [InlineData(70558, 30558, "Buy 3055800", "ORC")]
    [InlineData(70516, 30516, "Buy 3051600", "DWARF")]
    public async Task Starting_merchant_buy_and_sell_accept_client_wire_bypass(
        int objectId, int npcId, string buyCommand, string raceTag)
    {
        var catalog = NpcHtmlCatalog.LoadDefault();
        const string mapId = "shop_flat";
        var bench = new WorldBench(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            spawns: Spawns.Merchant(objectId, npcId, mapId: mapId),
            mapId: mapId,
            html: catalog,
            buyLists: BuyListCatalog.LoadDefault(),
            multisells: MultiSellCatalog.LoadDefault(),
            bypasses: BypassRegistry.CreateDefault(catalog));
        BenchPlayer actor = await bench.EnterAsync($"shop{objectId}", $"Hero{objectId}");

        Assert.Null(await actor.Talk(objectId));
        Assert.Null(await actor.BypassAsync(objectId, buyCommand));
        Assert.NotEmpty(bench.Rec.Of(nameof(IWorldEventPublisher.FanoutBuyList)));

        Assert.Null(await actor.BypassAsync(objectId, "Sell"));
        Assert.NotEmpty(bench.Rec.Of(nameof(IWorldEventPublisher.FanoutSellList)));
    }

    /// <summary>Verb list id from merchant HTML extract (literal <c>npc_%objectId%_</c> in datapack files).</summary>
    static string MerchantDatapackAction(string raw)
    {
        const string needle = "npc_%objectId%_";
        if (raw.StartsWith(needle, StringComparison.OrdinalIgnoreCase))
            return raw[needle.Length..].Trim();
        return raw.Trim();
    }

    static bool TryParseNpcId(string relative, out int npcId)
    {
        string file = Path.GetFileNameWithoutExtension(relative.Replace('\\', '/'));
        int dash = file.IndexOf('-');
        string idPart = dash < 0 ? file : file[..dash];
        return int.TryParse(idPart, out npcId);
    }
}