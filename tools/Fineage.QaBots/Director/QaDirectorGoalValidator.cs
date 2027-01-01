using System.Text.Json;
using Fineage.QaBots.Brain;
using Fineage.QaBots.Oracle;
using Fineage.QaBots.Perception;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Director;

public sealed class QaDirectorValidationContext
{
    public required IReadOnlyDictionary<string, PerceptionGround> ReachableGroundsById { get; init; }
    public required string Region { get; init; }
    public required IReadOnlySet<int> NearbyMerchantNpcIds { get; init; }
    public required int? BuyListId { get; init; }
    public required int? BuyItemId { get; init; }
}

public static class QaDirectorGoalValidator
{
    static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
    };

    public static bool TryParseAndValidate(
        string assistantJson,
        QaDirectorValidationContext context,
        BotPerceptionSnapshot perception,
        out QaDirectorGoal? goal,
        out string? error)
    {
        goal = null;
        error = null;

        string normalized = QaDirectorAssistantJson.Normalize(assistantJson);
        QaDirectorGoalResponseDto? dto;
        try
        {
            dto = JsonSerializer.Deserialize<QaDirectorGoalResponseDto>(normalized, JsonOptions);
        }
        catch (JsonException ex)
        {
            error = ex.Message;
            return false;
        }

        if (dto is null || string.IsNullOrWhiteSpace(dto.Kind))
        {
            error = $"missing kind (snippet: {QaDirectorAssistantJson.TruncateForLog(normalized)})";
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
                string? groundIdText = dto.HuntingGroundId?.Trim();
                if (string.IsNullOrWhiteSpace(groundIdText))
                {
                    error = $"huntingGroundId '{dto.HuntingGroundId}' not in reachable snap.grounds";
                    return false;
                }

                if (!context.ReachableGroundsById.TryGetValue(groundIdText, out PerceptionGround? groundRow)
                    || groundRow is null)
                {
                    error = $"huntingGroundId '{dto.HuntingGroundId}' not in reachable snap.grounds";
                    return false;
                }

                if (!HuntingGroundCatalog.TryGet(groundRow.Id, out HuntingGround ground))
                {
                    error = $"huntingGroundId '{dto.HuntingGroundId}' missing from catalog";
                    return false;
                }

                if (perception.Self.Lvl < ground.MinPlayerLevel || perception.Self.Lvl > ground.MaxPlayerLevel)
                {
                    error = $"hunting ground '{ground.Id}' level mismatch for L{perception.Self.Lvl}";
                    return false;
                }

                if (!string.Equals(ground.StarterVillage, context.Region, StringComparison.OrdinalIgnoreCase))
                {
                    error = $"hunting ground '{ground.Id}' wrong region (want {context.Region})";
                    return false;
                }

                goal = new QaDirectorGoal(kind, HuntingGroundId: ground.Id);
                return true;

            case QaDirectorGoalKind.Merchant:
                if (dto.NpcTemplateId is not int npcId || npcId <= 0
                    || !context.NearbyMerchantNpcIds.Contains(npcId))
                {
                    error = $"npcTemplateId {dto.NpcTemplateId} not a reachable merchant near bot";
                    return false;
                }

                if (context.BuyListId is not int listId || context.BuyItemId is not int itemId)
                {
                    error = "merchant goal requires bot buyListId/buyItemId";
                    return false;
                }

                if (dto.BuyListId is int dtoList && dtoList != listId)
                {
                    error = $"buyListId {dtoList} does not match merchant offer";
                    return false;
                }

                if (dto.BuyItemId is int dtoItem && dtoItem != itemId)
                {
                    error = $"buyItemId {dtoItem} does not match configured shot item";
                    return false;
                }

                goal = new QaDirectorGoal(
                    kind,
                    NpcTemplateId: npcId,
                    BuyListId: listId,
                    BuyItemId: itemId);
                return true;

            default:
                error = $"goal kind '{kind}' is not accepted (only HuntGround and Merchant)";
                return false;
        }
    }

    public static QaDirectorValidationContext BuildContext(BotPerceptionSnapshot perception, QaAutonomousBrainConfig config)
    {
        var grounds = perception.Grounds
            .GroupBy(g => g.Id, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var merchants = new HashSet<int>();
        foreach (PerceptionNpc npc in perception.Npcs)
        {
            if (npc.NpcId > 0 && npc.Dist < 4_000)
                merchants.Add(npc.NpcId);
        }

        return new QaDirectorValidationContext
        {
            ReachableGroundsById = grounds,
            Region = perception.Place.Region,
            NearbyMerchantNpcIds = merchants,
            BuyListId = config.BuyListId,
            BuyItemId = config.BuyItemId ?? config.ShotItemId,
        };
    }

    sealed class QaDirectorGoalResponseDto
    {
        public string? Kind { get; set; }
        public string? HuntingGroundId { get; set; }
        public int? NpcTemplateId { get; set; }
        public int? BuyListId { get; set; }
        public int? BuyItemId { get; set; }
    }
}