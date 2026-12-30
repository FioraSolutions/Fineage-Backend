using System.Collections.Concurrent;
using Fineage.Accounts;
using Fineage.Game;

namespace Fineage.Login.Cabinet;

/// <summary>Resolves item display names; logs each missing template id once.</summary>
public sealed class CabinetItemCatalog
{
    static readonly ConcurrentDictionary<int, byte> LoggedMissing = new();

    readonly ItemCatalog _catalog;
    readonly Action<string>? _warn;

    public CabinetItemCatalog(ItemCatalog catalog, Action<string>? warn = null)
    {
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _warn = warn;
    }

    public bool TryResolve(int itemId, out string? name, out bool templateMissing)
    {
        if (_catalog.TryGet(itemId, out ItemTemplate? template))
        {
            name = template.Name;
            templateMissing = false;
            return true;
        }

        name = null;
        templateMissing = true;
        if (LoggedMissing.TryAdd(itemId, 0))
        {
            _warn?.Invoke($"cabinet item template missing itemId={itemId}");
            FineageLogging.Write("cabinet", "error", "item_template_missing", ("itemId", itemId));
        }

        return false;
    }

    public bool TryGetBodySlot(int itemId, out BodySlot bodySlot)
    {
        bodySlot = BodySlot.None;
        return _catalog.TryGet(itemId, out ItemTemplate? template) && (bodySlot = template.BodySlot) != BodySlot.None;
    }
}