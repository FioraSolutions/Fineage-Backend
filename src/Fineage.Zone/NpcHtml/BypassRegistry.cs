using Fineage.Accounts;
using Fineage.Game.L10n;

namespace Fineage.Zone.NpcHtml;

/// <summary>
/// Command token to handler. The token is the first word, compared without case.
/// <c>quest_talk:</c> and <c>quest_event:</c> resolve to the Quest handler when one is registered.
/// </summary>
public sealed class BypassRegistry
{
    readonly object _gate = new();
    readonly Dictionary<string, IBypassHandler> _byCommand = new(StringComparer.OrdinalIgnoreCase);

    public void Register(IBypassHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        if (handler.Commands == null || handler.Commands.Count == 0)
            throw new ArgumentException("Handler has no commands.", nameof(handler));

        lock (_gate)
        {
            foreach (string command in handler.Commands)
            {
                if (string.IsNullOrWhiteSpace(command) || command.Contains(' ', StringComparison.Ordinal))
                    throw new ArgumentException($"Bypass command '{command}' is not a single token.", nameof(handler));
                _byCommand[command.Trim()] = handler;
            }
        }
    }

    public IBypassHandler? Find(string command)
    {
        var token = BypassCommands.Token(command);
        lock (_gate)
        {
            if (_byCommand.TryGetValue(token, out var handler))
                return handler;
            if (token.StartsWith("quest_talk:", StringComparison.OrdinalIgnoreCase) ||
                token.StartsWith("quest_event:", StringComparison.OrdinalIgnoreCase))
                return _byCommand.GetValueOrDefault("Quest");
            return null;
        }
    }

    /// <summary>
    /// The handler for a no-NPC bypass, or null when the command's handler needs an NPC origin. The decision is
    /// the handler's own <see cref="IBypassHandler.RequiresNpc"/> declaration — one source of truth, so a handler
    /// registered without the property can never be reached with npc 0 (#1238 round 2).
    /// </summary>
    public IBypassHandler? FindNpcLess(string command)
    {
        var handler = Find(command);
        return handler is { RequiresNpc: false } ? handler : null;
    }

    public IReadOnlyList<string> Commands
    {
        get
        {
            lock (_gate)
            {
                var names = _byCommand.Keys.ToArray();
                Array.Sort(names, StringComparer.OrdinalIgnoreCase);
                return names;
            }
        }
    }

    public static BypassRegistry CreateDefault(NpcHtmlCatalog html) =>
        CreateDefault(new LocalizedHtml(LocalizationCatalog.Empty(new FineageLocalizationLog()), html));

    public static BypassRegistry CreateDefault(LocalizedHtml pages)
    {
        ArgumentNullException.ThrowIfNull(pages);
        var registry = new BypassRegistry();
        registry.Register(new ChatBypassHandler(pages));
        registry.Register(new LinkBypassHandler(pages));
        registry.Register(new QuestBypassHandler());
        registry.Register(new ShopBypassHandler());
        registry.Register(new TerritoryBypassHandler());
        registry.Register(new TeleportBypassHandler());
        registry.Register(new NoblesSelectBypassHandler());
        registry.Register(new RequestNoblessBypassHandler());
        registry.Register(new OlympiadBypassHandler());
        registry.Register(new WarehouseBypassHandler());
        registry.Register(new FreightBypassHandler());
        registry.Register(new BuffBypassHandler());
        registry.Register(new TrainerBypassHandler());
        registry.Register(new FishermanBypassHandler());
        registry.Register(new RaidBossRankingBypassHandler());
        registry.Register(new DungeonGateBypassHandler());
        registry.Register(new LotoBypassHandler());
        registry.Register(new MonsterRaceBypassHandler());
        registry.Register(new SevenSignsBypassHandler());
        registry.Register(new SubclassBypassHandler());
        registry.Register(new WyvernRideBypassHandler());
        registry.Register(new PetEvolveBypassHandler());
        registry.Register(new RiftBypassHandler());
        registry.Register(new FestivalBypassHandler());
        registry.Register(new DoormanBypassHandler());
        registry.Register(new ClanHallManagerBypassHandler());
        registry.Register(new AugmentBypassHandler());
        registry.Register(new PlayerHelpBypassHandler(pages));
        return registry;
    }

    public const string NotImplemented =
        "<html><body>%npcname%:<br>That action is not implemented yet.</body></html>";
}
