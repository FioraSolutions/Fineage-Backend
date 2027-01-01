using System.Globalization;
using System.Xml.Linq;

namespace Fineage.QaBots.Oracle;

public readonly record struct AcisShopPrice(int BuyListId, int ItemId, int Price);

/// <summary>Merchant prices from aCis <c>ref/acis-382-stable/data/xml/buyLists.xml</c>.</summary>
public sealed class AcisShopPriceOracle
{
    readonly Dictionary<(int ListId, int ItemId), int> _prices = new();
    readonly Dictionary<int, HashSet<int>> _listsByNpc = new();

    public AcisShopPriceOracle(string repoRoot)
    {
        string path = Path.Combine(repoRoot, "ref", "acis-382-stable", "data", "xml", "buyLists.xml");
        if (!File.Exists(path))
            throw new FileNotFoundException($"aCis buyLists.xml missing: {path}");
        var doc = XDocument.Load(path);
        foreach (var list in doc.Root?.Elements().Where(e => e.Name.LocalName == "buyList") ?? [])
        {
            int listId = int.Parse(list.Attribute("id")!.Value, CultureInfo.InvariantCulture);
            int npcId = int.Parse(list.Attribute("npcId")!.Value, CultureInfo.InvariantCulture);
            if (!_listsByNpc.TryGetValue(npcId, out var set))
            {
                set = [];
                _listsByNpc[npcId] = set;
            }

            set.Add(listId);
            foreach (var product in list.Elements().Where(e => e.Name.LocalName == "product"))
            {
                if (product.Attribute("id") is not { } idAttr)
                {
                    throw new InvalidOperationException(
                        $"aCis buyLists.xml list {listId}: product row missing id attribute");
                }

                int itemId = int.Parse(idAttr.Value, CultureInfo.InvariantCulture);
                if (product.Attribute("price") is not { } priceAttr)
                    continue;
                int price = int.Parse(priceAttr.Value, CultureInfo.InvariantCulture);
                _prices[(listId, itemId)] = price;
            }
        }
    }

    public int RequirePrice(int buyListId, int itemId)
    {
        if (!_prices.TryGetValue((buyListId, itemId), out int price))
            throw new InvalidOperationException(
                $"aCis buyLists.xml: list {buyListId} has no product itemId={itemId}");
        return price;
    }

    public bool TryPrice(int buyListId, int itemId, out int price) =>
        _prices.TryGetValue((buyListId, itemId), out price);

    public IReadOnlyList<int> ListsForNpc(int npcId) =>
        _listsByNpc.TryGetValue(npcId, out var set) ? set.Order().ToList() : [];

    public IReadOnlyList<(int NpcId, int BuyListId)> FindBuyOffersForItem(int itemId)
    {
        var offers = new List<(int, int)>();
        foreach (var (npcId, listIds) in _listsByNpc)
        {
            foreach (int listId in listIds)
            {
                if (TryPrice(listId, itemId, out _))
                    offers.Add((npcId, listId));
            }
        }

        return offers;
    }

    public static IReadOnlyList<(int ListId, int ItemId, int ExpectedPrice)> QaShotAndSupplyProducts { get; } =
    [
        (14, 1835, 8),   // soulshot: merchant 30004
        (14, 2509, 17),  // spiritshot
        (14, 1060, 103), // lesser healing potion
        (14, 17, 2),     // wooden arrow
    ];
}