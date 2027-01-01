using Fineage.QaBots.Oracle;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Motors;

/// <summary>Protocol surface the motors use; simulated in unit tests.</summary>
public interface IMotorProtocol
{
    int SelfObjectId { get; }
    TimeProvider Time { get; }
    Sdk.QaFailedMoveCoordinateIgnore FailedMoveCoordinates { get; }
    QaWorldSnapshot Observe();
    bool IsDisconnected { get; }
    float MoveSpeed { get; }

    bool IsSitting { get; }
    void NoteObservationFrames();

    Task<bool> SendStandAsync(CancellationToken ct);
    Task<bool> SendSitAsync(CancellationToken ct);
    Task<SendMoveOutcome> SendMoveAsync(int destX, int destY, int destZ, CancellationToken ct);
    Task<bool> SendUnstuckAsync(CancellationToken ct);

    Task<bool> SendSelectAndAttackAsync(int targetObjectId, CancellationToken ct);
    Task<bool> SendPickupAsync(int groundObjectId, CancellationToken ct);
    void NotifyGroundLootPickupGain(int groundObjectId);

    bool ContainsMoveStateAfter(int frameMark);
    bool ContainsPositionCorrectionAfter(int frameMark);
    bool ContainsRejectAfter(int frameMark, out string? code);
    bool PollIncomingAttack(out int attackerObjectId);
    bool PollSelfHpDrop();
    bool ObserveKillAfter(int killsBefore);
    bool ObserveHitOnTargetAfter(int frameMark, int targetObjectId);
    int KillsBySelf { get; }
    int FrameCount { get; }

    int? PickNearestGroundLoot(int maxRange);
    IReadOnlyList<int> ListGroundLootInRange(int maxRange);
    void IgnoreGroundLoot(int groundObjectId, TimeSpan ttl);
    bool IsGroundLootIgnored(int groundObjectId);
    bool TryGetGroundItemPosition(int groundObjectId, out int x, out int y, out int z);
    bool IsGroundItemVisible(int groundObjectId);
    void RecordPickupFailed(int groundObjectId, int? x = null, int? y = null, int? z = null);
    bool ObserveInventoryGrew(long adenaBefore, int itemsBefore);
    bool ObserveInventoryGrewSince(long adenaBefore, int itemsBefore);

    bool TryPickAttackTarget(int? templateId, int maxRange, out int targetObjectId);
    bool TryPickHuntTarget(HuntingGround ground, int playerLevel, int maxRange, out int targetObjectId);
    bool IsAttackTargetAlive(int targetObjectId);
    bool HasPendingCombatApproach();
    void IgnoreHuntTarget(int objectId, TimeSpan ttl);
    void RecordFailedHuntEngagement(int objectId);
    void RecordHuntHit(int objectId);
    bool IsHuntTargetIgnored(int objectId);
    bool HasIgnoredHuntTargetsVisible(QaHuntSliceContext hunt);

    Task DelayAsync(TimeSpan delay, CancellationToken ct);
}

public enum SendMoveOutcome
{
    Sent,
    Refused,
}