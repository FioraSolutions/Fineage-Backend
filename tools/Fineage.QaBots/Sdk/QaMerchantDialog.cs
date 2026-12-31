namespace Fineage.QaBots.Sdk;

/// <summary>Picks merchant shop bypasses from the HTML the zone last showed (Mobius validateHtmlAction).</summary>
public static class QaMerchantDialog
{
    public static bool TryPickBuyLink(
        IReadOnlyList<QaHtmlLink> links,
        int preferredListId,
        out QaHtmlLink link,
        out int wireListId)
    {
        link = default;
        wireListId = 0;
        if (links.Count == 0)
            return false;

        QaHtmlLink? preferred = null;
        int preferredWire = 0;
        QaHtmlLink? firstBuy = null;
        int firstWire = 0;

        foreach (var candidate in links)
        {
            if (!TryParseBuyListId(candidate.BypassCommand, out int id))
                continue;
            firstBuy ??= candidate;
            firstWire = id;
            if (id == preferredListId)
            {
                preferred = candidate;
                preferredWire = id;
                break;
            }
        }

        if (preferred is { } hit)
        {
            link = hit;
            wireListId = preferredWire;
            return true;
        }

        if (firstBuy is { } fallback)
        {
            link = fallback;
            wireListId = firstWire;
            return true;
        }

        return false;
    }

    public static bool TryParseBuyListId(string bypassCommand, out int listId)
    {
        listId = 0;
        if (string.IsNullOrWhiteSpace(bypassCommand))
            return false;
        if (!bypassCommand.StartsWith("Buy", StringComparison.OrdinalIgnoreCase))
            return false;
        ReadOnlySpan<char> tail = bypassCommand.AsSpan(3).TrimStart();
        return int.TryParse(tail, out listId) && listId > 0;
    }
}