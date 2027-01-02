using System.Text.Json.Serialization;
using Fineage.Game.Verification;

namespace Fineage.Game.AntiBot;

public sealed record AntiBotFlaggedRow(
  string Account,
  int CharacterObjectId,
  string CharacterName,
  int Score,
  IReadOnlyList<BotSuspicionReasonTag> Reasons,
  long ScoredAtUnixMs,
  AntiBotVerificationStatus Verification,
  AntiBotSessionStatsRow SessionStats);

public sealed record AntiBotVerificationStatus(
  bool EffectivelyVerified,
  bool ReverifyRequired,
  bool EconomyFrozen,
  [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? TelegramUserId = null);

public sealed record AntiBotSessionStatsRow(
  int RecordedActionCount,
  long ContinuousActiveMilliseconds,
  int InstantSpawnReactionHits,
  int MultiboxSyncHits);

public static class AntiBotAdminModels
{
    public static AntiBotVerificationStatus ToStatus(AccountVerificationSnapshot verification) =>
        new(
            verification.IsEffectivelyVerified,
            verification.ReverifyRequired,
            verification.EconomyFrozen);

    public static AntiBotSessionStatsRow ToSessionStats(BotSuspicionSessionStats stats) =>
        new(
            stats.RecordedActionCount,
            stats.ContinuousActiveMilliseconds,
            stats.InstantSpawnReactionHits,
            stats.MultiboxSyncHits);
}