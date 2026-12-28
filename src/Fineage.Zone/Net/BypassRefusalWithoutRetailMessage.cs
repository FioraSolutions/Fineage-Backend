namespace Fineage.Zone.Net;

/// <summary>
/// Bypass paths that return these codes without calling <see cref="ZoneWorld.Refuse"/> or
/// <see cref="ZoneWorld.RefusePage"/> — no retail SystemMessage is fanned for the failure (#1513 PR checklist).
/// </summary>
internal static class BypassRefusalWithoutRetailMessage
{
    /// <summary>Documented codes for reviewers; not exhaustive of every handler-specific string constant.</summary>
    internal static readonly string[] Codes =
    [
        "world",
        "bad_request",
        Fineage.Protocol.NpcHtmlProtocol.HtmlAction,
        Fineage.Protocol.NpcHtmlProtocol.Attackable,
        Fineage.Protocol.QuestProtocol.Npc,
        Fineage.Protocol.InventoryProtocol.Dead,
        "range",
    ];
}