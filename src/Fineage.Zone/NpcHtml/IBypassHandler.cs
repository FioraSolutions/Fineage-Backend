namespace Fineage.Zone.NpcHtml;

/// <summary>
/// One bypass command family. Register it on <see cref="BypassRegistry"/>.
/// A later registration of the same command replaces the previous handler.
/// Shop work replaces Buy, Sell, Multisell, Wear, and Exchange.
/// Teleport, warehouse, and buff work replaces goto, showTeleports, the Deposit, Withdraw,
/// and package commands, SupportMagic, SupportBlessing, and GiveBlessing.
/// Handlers return a reply. The world applies it. They do not touch zone state.
/// </summary>
public interface IBypassHandler
{
    IReadOnlyList<string> Commands { get; }

    /// <summary>
    /// Whether this handler needs an NPC origin (Mobius <c>IBypassHandler.useBypass(command, player, target)</c>
    /// with a null target is only legal for handlers that never read it). The one declaration of "this command
    /// runs without an NPC" — the no-NPC dispatch branch asks the registered handler, never a second list.
    /// </summary>
    bool RequiresNpc => true;

    BypassReply Handle(BypassCall call);
}

/// <summary>The NPC and the player a bypass is aimed at. The command still includes its first token.</summary>
public sealed record BypassCall
{
    public required int NpcObjectId { get; init; }
    public required int NpcId { get; init; }
    public required string NpcName { get; init; }
    public required string NpcType { get; init; }
    public required string PlayerName { get; init; }
    public required string Command { get; init; }

    /// <summary>The player's language. Empty uses English.</summary>
    public string Language { get; init; } = Fineage.Game.L10n.PlayerLocale.Default;
}

/// <summary>What the world should send after a bypass. At most one of the actions is set.</summary>
public sealed class BypassReply
{
    public string? Html { get; init; }
    public bool ReplayTalk { get; init; }
    public bool ShowQuestList { get; init; }
    public bool QuestAction { get; init; }
    public int QuestId { get; init; }
    public string QuestEvent { get; init; } = "";
    public string? Error { get; init; }
    public int? BuyListId { get; init; }
    /// <summary>Mobius <c>Wear</c> → <c>ShopPreviewList</c>.</summary>
    public int? WearListId { get; init; }
    public bool OpenSell { get; init; }
    public int? MultiSellListId { get; init; }
    public bool MultiSellInventoryOnly { get; init; }

    /// <summary>
    /// The item id the page is stamped with (Mobius <c>NpcHtmlMessage(0, itemId)</c> for help pages).
    /// 0 for an ordinary NPC page.
    /// </summary>
    public int ItemId { get; init; }

    /// <summary>World-applied service. See <see cref="Fineage.Protocol.NpcServiceIntent"/>.</summary>
    public string? Service { get; init; }

    /// <summary>List name for a teleport. Empty for other services.</summary>
    public string ServiceArg { get; init; } = "";

    /// <summary>Location id for a teleport. -1 when unused.</summary>
    public int ServiceId { get; init; } = -1;

    public static BypassReply Page(string html) => new() { Html = html };

    public static BypassReply Page(string html, int itemId) => new() { Html = html, ItemId = itemId };

    public static BypassReply ServiceCall(string service, string arg = "", int id = -1) => new()
    {
        Service = service,
        ServiceArg = arg ?? "",
        ServiceId = id
    };

    public static BypassReply Buy(int listId) => new() { BuyListId = listId };

    public static BypassReply Wear(int listId) => new() { WearListId = listId };

    public static BypassReply Sell() => new() { OpenSell = true };

    public static BypassReply MultiSell(int listId, bool inventoryOnly) => new()
    {
        MultiSellListId = listId,
        MultiSellInventoryOnly = inventoryOnly
    };

    public static BypassReply TalkAgain() => new() { ReplayTalk = true };

    public static BypassReply QuestList() => new() { ShowQuestList = true };

    public static BypassReply Quest(int questId, string? evt) => new()
    {
        QuestAction = true,
        QuestId = questId,
        QuestEvent = evt ?? ""
    };

    public static BypassReply Fail(string error) => new() { Error = error };

    /// <summary>Mobius script bypass with a non-numeric name (<c>Quest FirstClassTransferTalk ...</c>, village masters).</summary>
    public string? ScriptName { get; init; }

    public string ScriptEvent { get; init; } = "";

    public static BypassReply Script(string name, string? evt) => new() { ScriptName = name, ScriptEvent = evt ?? "" };
}
