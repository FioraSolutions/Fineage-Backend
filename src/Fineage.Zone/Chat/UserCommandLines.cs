using System.Globalization;
using Fineage.Game.L10n;
using Fineage.Protocol;

namespace Fineage.Zone.Chat;

/// <summary>System chat lines for Interlude user commands.</summary>
public static class UserCommandLines
{
    public static SystemMessageMsg? CurrentLocation(int messageId, int x, int y, int z)
    {
        if (!LocSystemMessageCatalog.TryGet(messageId, out var entry))
            return null;

        string text = LocSystemMessageCatalog.FormatEnglish(entry, x, y, z);
        string[] pars = entry.IncludesCoordinates
            ?
            [
                LocSystemMessageCatalog.CoordString(x),
                LocSystemMessageCatalog.CoordString(y),
                LocSystemMessageCatalog.CoordString(z)
            ]
            : [];

        return new SystemMessageMsg
        {
            Id = messageId,
            Key = entry.L10nKey,
            Text = text,
            Params = pars
        };
    }

    public static SystemMessageMsg UnknownRegionCoordinates(int x, int y, int z) => new()
    {
        Id = ChatProtocol.SystemPlain,
        Params = [],
        Text = LocSystemMessageCatalog.FormatFallbackCoordinates(x, y, z)
    };
}