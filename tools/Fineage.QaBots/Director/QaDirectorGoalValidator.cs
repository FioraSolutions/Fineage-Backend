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
    public required IReadOnlyDictionary<int, int> MerchantBuyListByNpcId { get; init; }
    public required int ShotItemId { get; init; }
    public required int MinShotStack { get; init; }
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

                HuntingGround ground;
                try
                {
                    ground = HuntingGroundSelector.Require(groundRow.Id);
                }
                catch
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
                if (perception.Self.Shots >= context.MinShotStack)
                {
                    error = $"shots already sufficient ({perception.Self.Shots} >= {context.MinShotStack})";
                    return false;
                }

                if (dto.NpcTemplateId is not int npcId || npcId <= 0
                    || !context.NearbyMerchantNpcIds.Contains(npcId))
                {
                    error = $"npcTemplateId {dto.NpcTemplateId} not a reachable merchant near bot";
                    return false;
                }

                if (!context.MerchantBuyListByNpcId.TryGetValue(npcId, out int listId))
                {
                    error = $"npcTemplateId {npcId} has no known buy list for shot item {context.ShotItemId}";
                    return false;
                }

                if (dto.BuyListId is int dtoList && dtoList != listId)
                {
                    error = $"buyListId {dtoList} does not match merchant offer";
                    return false;
                }

                if (dto.BuyItemId is int dtoItem && dtoItem != context.ShotItemId)
                {
                    error = $"buyItemId {dtoItem} does not match configured shot item";
                    return false;
                }

                goal = new QaDirectorGoal(
                    kind,
                    NpcTemplateId: npcId,
                    BuyListId: listId,
                    BuyItemId: context.ShotItemId);
                return true;

            default:
                error = $"goal kind '{kind}' is not accepted (only HuntGround and Merchant)";
                return false;
        }
    }

    public static bool IsGoalStillValid(
        QaDirectorGoal goal,
        QaWorldSnapshot snap,
        BotPerceptionSnapshot perception,
        QaAutonomousBrainConfig config)
    {
        var context = BuildContext(perception, config, snap);
        return goal.Kind switch
        {
            QaDirectorGoalKind.HuntGround => goal.HuntingGroundId is string id
                && context.ReachableGroundsById.ContainsKey(id)
                && TryResolveGround(id, out HuntingGround g)
                && perception.Self.Lvl >= g.MinPlayerLevel
                && perception.Self.Lvl <= g.MaxPlayerLevel
                && string.Equals(g.StarterVillage, context.Region, StringComparison.OrdinalIgnoreCase),
            QaDirectorGoalKind.Merchant => goal.NpcTemplateId is int npc
                && context.NearbyMerchantNpcIds.Contains(npc)
                && context.MerchantBuyListByNpcId.ContainsKey(npc),
            _ => false,
        };
    }

    public static QaDirectorValidationContext BuildContext(
        BotPerceptionSnapshot perception,
        QaAutonomousBrainConfig config,
        QaWorldSnapshot snap)
    {
        var grounds = perception.Grounds
            .GroupBy(g => g.Id, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        int shotItemId = config.BuyItemId ?? config.ShotItemId;
        var merchantBuyLists = new Dictionary<int, int>();
        var oracle = new AcisShopPriceOracle(AcisClassSkillOracle.FindRepoRoot());
        foreach (var (npcId, listId) in oracle.FindBuyOffersForItem(shotItemId))
        {
            if (!QaSpawnNpcAnchorIndex.TryGetNearest(
                    npcId,
                    snap.X,
                    snap.Y,
                    QaSoulshotMerchantResolver.MaxReach2d,
                    out _,
                    out _,
                    out _))
                continue;

            merchantBuyLists[npcId] = listId;
        }

        return new QaDirectorValidationContext
        {
            ReachableGroundsById = grounds,
            Region = perception.Place.Region,
            NearbyMerchantNpcIds = merchantBuyLists.Keys.ToHashSet(),
            MerchantBuyListByNpcId = merchantBuyLists,
            ShotItemId = shotItemId,
            MinShotStack = config.MinShotStack,
        };
    }

    static bool TryResolveGround(string id, out HuntingGround ground)
    {
        try
        {
            ground = HuntingGroundSelector.Require(id);
            return true;
        }
        catch
        {
            ground = default;
            return false;
        }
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