using Fineage.LoadTest.Travel;
using Fineage.QaBots.Behaviors;

namespace Fineage.QaBots.Sdk;

public interface IQaActionChannel
{
    int BotId { get; }
    QaTraceRingBuffer Trace { get; }
    Task<QaWorldSnapshot> ObserveAsync(CancellationToken ct);
    Task<QaActionResult> MoveToAsync(int x, int y, int z, TimeSpan budget, CancellationToken ct, int arrivalRadius = 200);
    Task<QaActionResult> AttackAsync(int targetObjectId, TimeSpan budget, CancellationToken ct);
    /// <summary>One select+attack burst, then wait for a kill — does not spin on early AttackState fanout (avoids zone rate limits).</summary>
    Task<QaActionResult> AttackUntilKillAsync(int targetObjectId, TimeSpan budget, CancellationToken ct);
    Task<QaActionResult> PickupAsync(int groundObjectId, TimeSpan budget, CancellationToken ct);
    Task<QaActionResult> UseItemAsync(int inventoryObjectId, TimeSpan budget, CancellationToken ct);
    Task<QaActionResult> SitRestAsync(TimeSpan budget, CancellationToken ct);
    Task<QaActionResult> ReviveToVillageAsync(TimeSpan budget, CancellationToken ct);
    Task<QaActionResult> RelogAsync(TimeSpan budget, CancellationToken ct);
    /// <summary>Talk and follow server HTML links until <paramref name="expectCond"/> or budget ends.</summary>
    Task<QaActionResult> QuestDialogAsync(
        int npcTemplateId,
        int questId,
        int? expectCond,
        int? expectItemId,
        string? linkLabelContains,
        TimeSpan budget,
        CancellationToken ct);
    Task<QaActionResult> GatekeeperTravelAsync(
        int gatekeeperNpcTemplateId,
        string teleportList,
        int destinationId,
        TeleportDestination expected,
        int expectedAdenaFee,
        TimeSpan budget,
        CancellationToken ct);
    Task<QaActionResult> BuyFromMerchantAsync(
        int merchantNpcTemplateId,
        int buyListId,
        int itemId,
        int count,
        QaInventoryLedger ledger,
        TimeSpan budget,
        CancellationToken ct);
    Task<QaActionResult> EnableAutoSoulshotAsync(int shotItemId, bool enable, TimeSpan budget, CancellationToken ct);
    Task<QaActionResult> VerifyShotConsumptionAsync(
        int shotItemId,
        int targetObjectId,
        TimeSpan budget,
        CancellationToken ct);
    IReadOnlyList<QaPendingCommand> PendingCommands { get; }
}

public sealed record QaPendingCommand(string Name, DateTimeOffset SentAt, TimeSpan Budget, string Detail);