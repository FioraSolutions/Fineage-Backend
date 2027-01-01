using System.Text.Json;
using Fineage.QaBots.Oracle;
using Fineage.QaBots.Perception;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Director;

public sealed class QaDirectorValidationContext
{
    public required IReadOnlySet<int> KnownGatekeeperNpcIds { get; init; }
    public required IReadOnlySet<int> QuestIdsFromSnapshot { get; init; }
}

public static class QaDirectorGoalValidator
{
    static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
    };

    static readonly HashSet<string> KnownModes = new(StringComparer.OrdinalIgnoreCase)
    {
        "hunt",
        "quest",
        "merchant",
        "travel",
        "idle",
        "rest",
    };

    public static bool TryParseAndValidate(
        string assistantJson,
        QaDirectorValidationContext context,
        QaWorldSnapshot snap,
        out QaDirectorGoal? goal,
        out string? error)
    {
        goal = null;
        error = null;

        QaDirectorGoalResponseDto? dto;
        try
        {
            dto = JsonSerializer.Deserialize<QaDirectorGoalResponseDto>(assistantJson, JsonOptions);
        }
        catch (JsonException ex)
        {
            error = ex.Message;
            return false;
        }

        if (dto is null || string.IsNullOrWhiteSpace(dto.Kind))
        {
            error = "missing kind";
            return false;
        }

        if (!Enum.TryParse<QaDirectorGoalKind>(dto.Kind, ignoreCase: true, out QaDirectorGoalKind kind))
        {
            error = $"unknown kind '{dto.Kind}'";
            return false;
        }

        switch (kind)
        {
            case QaDirectorGoalKind.HuntGround:
                if (string.IsNullOrWhiteSpace(dto.HuntingGroundId)
                    || !HuntingGroundCatalog.TryGet(dto.HuntingGroundId.Trim(), out var ground))
                {
                    error = $"invalid huntingGroundId '{dto.HuntingGroundId}'";
                    return false;
                }

                if (!IsNearGroundOrCatalog(ground, snap))
                {
                    error = $"hunting ground '{dto.HuntingGroundId}' unreachable from current coords";
                    return false;
                }

                goal = new QaDirectorGoal(kind, HuntingGroundId: ground.Id);
                return true;

            case QaDirectorGoalKind.Quest:
                if (dto.QuestId is not int questId || questId <= 0
                    || !context.QuestIdsFromSnapshot.Contains(questId))
                {
                    error = $"questId {dto.QuestId} not in active quest snapshot";
                    return false;
                }

                goal = new QaDirectorGoal(kind, QuestId: questId);
                return true;

            case QaDirectorGoalKind.Merchant:
                if (dto.NpcTemplateId is not int npcId || npcId <= 0
                    || !QaNpcAnchorCatalog.TryGetNearest(npcId, snap.X, snap.Y, out _, out _, out _))
                {
                    error = $"npcTemplateId {dto.NpcTemplateId} has no known anchor near bot";
                    return false;
                }

                goal = new QaDirectorGoal(kind, NpcTemplateId: npcId);
                return true;

            case QaDirectorGoalKind.Town:
                int? gkId = dto.TownId ?? dto.TownGatekeeperNpcId;
                if (gkId is not int townGk || townGk <= 0 || !context.KnownGatekeeperNpcIds.Contains(townGk))
                {
                    error = $"townId/gatekeeper {gkId} is not a known gatekeeper npc";
                    return false;
                }

                goal = new QaDirectorGoal(kind, TownGatekeeperNpcId: townGk);
                return true;

            case QaDirectorGoalKind.Mode:
                if (string.IsNullOrWhiteSpace(dto.Mode) || !KnownModes.Contains(dto.Mode.Trim()))
                {
                    error = $"unknown mode '{dto.Mode}'";
                    return false;
                }

                goal = new QaDirectorGoal(kind, Mode: dto.Mode.Trim().ToLowerInvariant());
                return true;

            case QaDirectorGoalKind.Idle:
                goal = new QaDirectorGoal(kind);
                return true;

            default:
                error = $"unsupported kind {kind}";
                return false;
        }
    }

    static bool IsNearGroundOrCatalog(HuntingGround ground, QaWorldSnapshot snap)
    {
        long dx = snap.X - ground.HuntAnchorX;
        long dy = snap.Y - ground.HuntAnchorY;
        long dist2 = dx * dx + dy * dy;
        const long maxReach2d = 120_000L;
        return dist2 <= maxReach2d * maxReach2d;
    }

    public static QaDirectorValidationContext BuildContext(QaWorldSnapshot snap, BotPerceptionSnapshot perception)
    {
        var quests = new HashSet<int>();
        foreach (PerceptionQuest q in perception.Quests)
            quests.Add(q.Id);
        foreach (var q in snap.ActiveQuests)
            quests.Add(q.QuestId);

        return new QaDirectorValidationContext
        {
            KnownGatekeeperNpcIds = QaDirectorKnownGatekeepers.Ids,
            QuestIdsFromSnapshot = quests,
        };
    }

    sealed class QaDirectorGoalResponseDto
    {
        public string? Kind { get; set; }
        public string? HuntingGroundId { get; set; }
        public int? QuestId { get; set; }
        public int? NpcTemplateId { get; set; }
        public int? TownId { get; set; }
        public int? TownGatekeeperNpcId { get; set; }
        public string? Mode { get; set; }
    }
}