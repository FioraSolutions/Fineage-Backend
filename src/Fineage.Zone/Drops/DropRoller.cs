namespace Fineage.Zone.Drops;

/// <summary>
/// aCis Interlude C6 reward rolling (<c>L2Attackable.calculateRewardItem</c> / <c>calculateCategorizedRewardItem</c>).
/// Spoil uses independent per-line rolls; death uses category-first picking with <see cref="MaxChance"/>.
/// </summary>
public static class DropRoller
{
    public const int AdenaItemId = 57;
    public const int MaxChance = 1_000_000;

    public static IReadOnlyList<DropStack> RollDeath(
        DropNpcDefinition definition,
        Random random,
        DropRates? rates = null,
        int victimLevel = 0,
        int attackerLevel = 0,
        bool raid = false,
        bool seeded = false)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(random);
        rates ??= DropRates.Retail;
        int effectiveAttacker = attackerLevel > 0 ? attackerLevel : victimLevel;
        int levelModifier = CalculateLevelModifierForDrop(victimLevel, effectiveAttacker);

        var stacks = new List<DropStack>();
        foreach (var category in definition.Death.Categories)
        {
            if (seeded)
            {
                var seedDrop = PickSeedAllowedDrop(category.Drops);
                if (seedDrop == null)
                    continue;
                var seedStack = CalculateRewardItem(seedDrop, random, levelModifier, isSweep: false, raid, rates);
                if (seedStack.HasValue)
                    stacks.Add(seedStack.Value);
                continue;
            }

            var categorized = CalculateCategorizedRewardItem(category, random, levelModifier, raid, rates);
            if (categorized.HasValue)
                stacks.Add(categorized.Value);
        }

        return stacks;
    }

    /// <summary>Seasonal/event extras keep Mobius-style grouped percent rolls (not aCis NPC drops).</summary>
    public static IReadOnlyList<DropStack> RollEventDeath(
        IReadOnlyList<DropGroupDefinition> groups,
        Random random,
        DropRates? rates = null,
        int victimLevel = 0,
        int attackerLevel = 0,
        bool raid = false)
    {
        if (groups.Count == 0)
            return [];
        rates ??= DropRates.Retail;
        return RollEventGroups(groups, random, rates, rates.DeathDropChanceMultiplier, rates.DeathDropAmountMultiplier);
    }

    public static IReadOnlyList<DropStack> RollSpoil(
        DropNpcDefinition definition,
        Random random,
        DropRates? rates = null,
        int victimLevel = 0,
        int attackerLevel = 0,
        bool raid = false)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(random);
        if (definition.Spoil == null || definition.Spoil.Drops.Count == 0)
            return [];

        rates ??= DropRates.Retail;
        int effectiveAttacker = attackerLevel > 0 ? attackerLevel : victimLevel;
        int levelModifier = CalculateLevelModifierForDrop(victimLevel, effectiveAttacker);

        var stacks = new List<DropStack>();
        foreach (var drop in definition.Spoil.Drops)
        {
            var spoilStack = CalculateRewardItem(drop, random, levelModifier, isSweep: true, raid, rates);
            if (spoilStack.HasValue)
                stacks.Add(spoilStack.Value);
        }

        return stacks;
    }

    [Obsolete("Use RollSpoil")]
    public static IReadOnlyList<DropStack> RollCorpse(
        DropNpcDefinition definition,
        Random random,
        DropRates? rates = null,
        int victimLevel = 0,
        int attackerLevel = 0,
        bool raid = false) =>
        RollSpoil(definition, random, rates, victimLevel, attackerLevel, raid);

    /// <summary>aCis <c>calculateLevelModifierForDrop</c> (deep-blue penalty percent subtracted from chances).</summary>
    public static int CalculateLevelModifierForDrop(int victimLevel, int attackerLevel)
    {
        if (attackerLevel - 9 < victimLevel)
            return 0;
        return (attackerLevel - (victimLevel + 8)) * 9;
    }

    /// <summary>Expected categorized pre-roll success probability at retail rates with a 100%-of-max category table.</summary>
    public static double DeepBlueAllowPercent(int victimLevel, int attackerLevel, bool adena, DropRates? rates = null)
    {
        rates ??= DropRates.Retail;
        int levelModifier = CalculateLevelModifierForDrop(victimLevel, attackerLevel);
        double scaled = ScaleChance(MaxChance, levelModifier, adena, isSweep: false, raid: false, rates, applyRates: false);
        if (scaled < 1)
            scaled = 1;
        return Math.Min(100d, scaled / MaxChance * 100d);
    }

    public static double DeepBlueAllowFraction(int victimLevel, int attackerLevel, bool adena, DropRates rates) =>
        DeepBlueAllowPercent(victimLevel, attackerLevel, adena, rates) / 100d;

    public static int ResolveHighestAttackerLevel(
        int victimLevel,
        int fallbackAttackerLevel,
        IReadOnlyDictionary<int, long>? damageBy,
        Func<int, int?> resolveAttackerLevel)
    {
        int highest = fallbackAttackerLevel;
        if (damageBy is not { Count: > 0 })
            return highest > 0 ? highest : victimLevel;

        foreach (var (attackerId, dealt) in damageBy)
        {
            if (dealt <= 0)
                continue;
            int? level = resolveAttackerLevel(attackerId);
            if (level is > 0 and var l && l > highest)
                highest = l;
        }

        return highest > 0 ? highest : victimLevel;
    }

    static DropStack? CalculateCategorizedRewardItem(
        DropCategoryDefinition category,
        Random random,
        int levelModifier,
        bool raid,
        DropRates rates)
    {
        long baseCategoryChance = category.CategoryChanceSum();
        if (baseCategoryChance <= 0)
            return null;

        double categoryDropChance = ScaleCategoryChance(baseCategoryChance, levelModifier, raid, rates);
        if (RndMax(random) >= categoryDropChance)
            return null;

        var drop = PickWeighted(category.Drops, random, raid);
        if (drop == null)
            return null;

        bool adena = drop.ItemId == AdenaItemId;
        double dropChance = drop.Chance;
        if (adena)
            dropChance *= rates.DeathDropChanceMultiplier;
        else
            dropChance *= ItemRateMultiplier(raid, rates);
        if (dropChance < MaxChance)
            dropChance = MaxChance;

        int count = RollItemQuantity(drop, dropChance, random, rates, adenaAmount: adena);
        return count > 0 ? new DropStack(drop.ItemId, count) : null;
    }

    static DropStack? CalculateRewardItem(
        DropItemDefinition drop,
        Random random,
        int levelModifier,
        bool isSweep,
        bool raid,
        DropRates rates)
    {
        double dropChance = ScaleChance(drop.Chance, levelModifier, drop.ItemId == AdenaItemId, isSweep, raid, rates, applyRates: true);
        if (RndMax(random) >= dropChance)
            return null;

        int count = RollItemQuantity(drop, dropChance, random, rates, adenaAmount: drop.ItemId == AdenaItemId);
        return count > 0 ? new DropStack(drop.ItemId, count) : null;
    }

    static double ScaleCategoryChance(long baseCategoryChance, int levelModifier, bool raid, DropRates rates)
    {
        double categoryDropChance = baseCategoryChance;
        if (levelModifier > 0)
        {
            int deepBlueDrop = 3;
            categoryDropChance = (categoryDropChance - (categoryDropChance * levelModifier / 100d)) / deepBlueDrop;
        }

        categoryDropChance *= ItemRateMultiplier(raid, rates);
        return Math.Max(1, categoryDropChance);
    }

    static double ScaleChance(
        double rawChance,
        int levelModifier,
        bool adena,
        bool isSweep,
        bool raid,
        DropRates rates,
        bool applyRates)
    {
        double dropChance = rawChance;
        if (levelModifier > 0)
        {
            int deepBlueDrop = 3;
            if (adena)
            {
                int itemRate = (int)Math.Max(1, Math.Floor(rates.DeathDropChanceMultiplier));
                deepBlueDrop *= itemRate;
            }

            dropChance = (dropChance - (dropChance * levelModifier / 100d)) / deepBlueDrop;
        }

        if (applyRates)
        {
            if (adena)
                dropChance *= rates.DeathDropChanceMultiplier;
            else if (isSweep)
                dropChance *= rates.CorpseDropChanceMultiplier;
            else
                dropChance *= ItemRateMultiplier(raid, rates);
        }

        return Math.Max(1, dropChance);
    }

    static int RollItemQuantity(DropItemDefinition drop, double dropChance, Random random, DropRates rates, bool adenaAmount)
    {
        int min = drop.Min;
        int max = drop.Max;
        int itemCount = 0;
        double chance = dropChance;
        int randomRoll = RndMax(random);
        while (randomRoll < chance)
        {
            itemCount += RollCount(min, max, ItemAmountMultiplier(drop.ItemId, rates, adenaAmount), random);
            chance -= MaxChance;
        }

        return itemCount;
    }

    static double ItemRateMultiplier(bool raid, DropRates rates) =>
        raid ? rates.DeathDropChanceMultiplier : rates.DeathDropChanceMultiplier;

    static double ItemAmountMultiplier(int itemId, DropRates rates, bool adenaPath)
    {
        double mul = adenaPath ? rates.DeathDropAmountMultiplier : rates.DeathDropAmountMultiplier;
        if (itemId == AdenaItemId && rates.AdenaAmountMultiplier > 0)
            mul *= rates.AdenaAmountMultiplier;
        return mul;
    }

    static DropItemDefinition? PickWeighted(IReadOnlyList<DropItemDefinition> drops, Random random, bool raid)
    {
        long sum = 0;
        foreach (var d in drops)
            sum += (long)Math.Max(0, d.Chance);
        if (sum <= 0)
            return null;

        if (sum > int.MaxValue)
            throw new InvalidOperationException($"category drop weight sum {sum} exceeds int.MaxValue");
        int pick = random.Next((int)sum);
        foreach (var d in drops)
        {
            int w = (int)Math.Max(0, d.Chance);
            pick -= w;
            if (pick < 0)
                return d;
        }

        return drops[^1];
    }

    static DropItemDefinition? PickSeedAllowedDrop(IReadOnlyList<DropItemDefinition> drops)
    {
        foreach (var d in drops)
        {
            if (d.ItemId is AdenaItemId or 6360 or 6361 or 6362)
                return d;
        }

        return null;
    }

    static int RndMax(Random random) => random.Next(MaxChance);

    static int RollCount(int min, int max, double amountMultiplier, Random random)
    {
        if (max < min)
            (min, max) = (max, min);
        int baseCount = min == max ? min : random.Next(min, max + 1);
        if (amountMultiplier <= 0)
            return 0;
        int scaled = (int)Math.Floor(baseCount * amountMultiplier);
        return Math.Max(scaled, baseCount > 0 ? 1 : 0);
    }

    static List<DropStack> RollEventGroups(
        IReadOnlyList<DropGroupDefinition> groups,
        Random random,
        DropRates rates,
        double chanceMultiplier,
        double amountMultiplier)
    {
        var stacks = new List<DropStack>();
        foreach (var group in groups)
        {
            foreach (var item in group.Items)
            {
                double groupItemChance = item.Chance * (group.Chance / 100d) * chanceMultiplier;
                if (random.NextDouble() * 100 >= groupItemChance)
                    continue;

                int count = RollCount(item.Min, item.Max, ItemAmountMultiplier(item.ItemId, rates, item.ItemId == AdenaItemId), random);
                if (count > 0)
                    stacks.Add(new DropStack(item.ItemId, count));
                break;
            }
        }

        return stacks;
    }
}