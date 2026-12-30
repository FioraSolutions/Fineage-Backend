namespace Fineage.QaBots.Sdk;

public interface IQaActionChannel
{
    int BotId { get; }
    QaTraceRingBuffer Trace { get; }
    Task<QaWorldSnapshot> ObserveAsync(CancellationToken ct);
    Task<QaActionResult> MoveToAsync(int x, int y, int z, TimeSpan budget, CancellationToken ct);
    Task<QaActionResult> AttackAsync(int targetObjectId, TimeSpan budget, CancellationToken ct);
    Task<QaActionResult> PickupAsync(int groundObjectId, TimeSpan budget, CancellationToken ct);
    Task<QaActionResult> UseItemAsync(int inventoryObjectId, TimeSpan budget, CancellationToken ct);
    Task<QaActionResult> SitRestAsync(TimeSpan budget, CancellationToken ct);
    Task<QaActionResult> RelogAsync(TimeSpan budget, CancellationToken ct);
    IReadOnlyList<QaPendingCommand> PendingCommands { get; }
}

public sealed record QaPendingCommand(string Name, DateTimeOffset SentAt, TimeSpan Budget, string Detail);