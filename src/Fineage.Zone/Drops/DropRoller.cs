namespace Fineage.Zone.Drops;

/// <summary>
/// Mobius-style grouped death rolls at retail rates (x1), with aCis Interlude deep-blue penalty on top.
/// Spoil uses the ungrouped corpse list and never becomes a ground drop; quest items bypass this roller.
/// </summary>
public static class DropRoller
{
    public const int AdenaItemId = 57;
    public const int DropMaxOccurrencesNormal = 2;
    public const int DropMaxOccurrencesRaid = 7;

    /// <summary>aCis/Prima: deep-blue rules apply when attacker is at least this many levels above the victim.</summary>
    public const int DeepBlueMinGap = 9;

    /// <summary>At this gap and above, deep-blue pre-roll chance is strictly zero (no 1-in-1M floor).</summary>
    public const int DeepBlueZeroGap = 20;

    public static IReadOnlyList<DropStack> RollDeath(
        DropNpcDefinition definition,
        Random random,
        DropRates? rates = null,
        int victimLevel = 0,
        int attackerLevel = 0,
        bool raid = false)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(random);
        rates ??= DropRates.Retail;
        return RollGroups(definition.Death.Groups, random, rates, rates.DeathDropChanceMultiplier, rates.DeathDropAmountMultiplier,
            victimLevel, attackerLevel, raid, applyDeepBlue: true);
    }

    /// <summary>Mobius <c>doEventDrop</c>: each configured group may add one extra stack (no deep-blue reuse).</summary>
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
        return RollGroups(groups, random, rates, rates.DeathDropChanceMultiplier, rates.DeathDropAmountMultiplier,
            victimLevel, attackerLevel, raid, applyDeepBlue: false);
    }

    public static IReadOnlyList<DropStack> RollCorpse(
        DropNpcDefinition definition,
        Random random,
        DropRates? rates = null,
        int victimLevel = 0,
        int attackerLevel = 0,
        bool raid = false)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(random);
        if (definition.Corpse == null)
            return [];

        rates ??= DropRates.Retail;
        var groups = new List<DropGroupDefinition>(definition.Corpse.Items.Count);
        foreach (var item in definition.Corpse.Items)
        {
            groups.Add(new DropGroupDefinition
            {
                Chance = item.Chance,
                Items =
                [
                    new DropItemDefinition { ItemId = item.ItemId, Min = item.Min, Max = item.Max, Chance = 100 }
                ]
            });
        }

        return RollGroups(groups, random, rates, rates.CorpseDropChanceMultiplier, rates.CorpseDropAmountMultiplier,
            victimLevel, attackerLevel, raid, applyDeepBlue: true);
    }

    /// <summary>
    /// Mobius <c>Attackable.calculateLevelModifierForDrop</c> / aCis <c>players.properties</c>:
    /// <c>gap = attackerLevel - victimLevel</c>; if <c>gap &lt; 9</c> no penalty; else
    /// <c>levelMod = max(0, 100 - 9 * (gap - 8))</c> and base chance scales by <c>levelMod / 100 / deepBlueDrop</c>
    /// with <c>deepBlueDrop = 3</c> on deep-blue mobs. Adena (item 57) further divides by the server item drop rate
    /// (aCis <c>RATE_DROP_ITEMS</c> at x1, not the adena amount rate) so boosted drop servers keep adena scarce on
    /// deep-blue mobs. Raid bosses use the same level gap modifier on this pre-roll (no bypass).
    /// </summary>
    public static double DeepBlueAllowFraction(int victimLevel, int attackerLevel, bool adena, DropRates rates)
    {
        if (victimLevel <= 0)
            return 1d;

        int gap = attackerLevel - victimLevel;
        if (gap < DeepBlueMinGap)
            return 1d;

        // At gap ≥ <see cref="DeepBlueZeroGap"/> the pre-roll is strictly 0%. aCis retains Math.max(chance, 1) on a
        // 1-in-1,000,000 remainder; Fineage omits that floor (Nikita's intentional deviation).
        if (gap >= DeepBlueZeroGap)
            return 0d;

        int levelMod = Math.Max(0, 100 - 9 * (gap - 8));
        double fraction = levelMod / 100d / 3d;
        if (!adena)
            return fraction;

        // aCis L2Attackable.calculateRewardItem: adena deepBlueDrop *= (int) item drop rate at x1 divisor only.
        double itemDropRate = Math.Max(1d, rates.DeathDropChanceMultiplier);
        return fraction / itemDropRate;
    }

    /// <summary>Pre-roll gate chance in [0, 100] (aCis deep-blue parity).</summary>
    public static double DeepBlueAllowPercent(int victimLevel, int attackerLevel, bool adena, DropRates? rates = null) =>
        DeepBlueAllowFraction(victimLevel, attackerLevel, adena, rates ?? DropRates.Retail) * 100d;

    /// <summary>
    /// aCis anti-leech: highest level among everyone who dealt damage, else <paramref name="fallbackAttackerLevel"/>.
    /// </summary>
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

    static List<DropStack> RollGroups(
        IReadOnlyList<DropGroupDefinition> groups,
        Random random,
        DropRates rates,
        double chanceMultiplier,
        double amountMultiplier,
        int victimLevel,
        int attackerLevel,
        bool raid,
        bool applyDeepBlue)
    {
        var calculated = new List<Rolled>();
        var randomDrops = new List<Rolled>();
        Rolled? cached = null;
        int occurrences = raid ? DropMaxOccurrencesRaid : DropMaxOccurrencesNormal;
        bool retailRate = chanceMultiplier == 1;
        int effectiveAttacker = attackerLevel > 0 ? attackerLevel : victimLevel;

        foreach (var group in groups)
        {
            double totalChance = 0;
            foreach (var item in group.Items)
            {
                if (retailRate)
                    totalChance += Math.Max(0, item.Chance);
                else
                    totalChance = Math.Max(0, item.Chance);

                double groupItemChance = totalChance * (group.Chance / 100d) * chanceMultiplier;

                if (occurrences == 0 && groupItemChance < 100 && randomDrops.Count > 0 && calculated.Count > 0)
                {
                    if (retailRate)
                    {
                        cached = randomDrops[0];
                        randomDrops.RemoveAt(0);
                        calculated.Remove(cached);
                    }

                    occurrences = 1;
                }

                if (random.NextDouble() * 100 >= groupItemChance)
                    continue;

                bool adena = item.ItemId == AdenaItemId;
                double allow = applyDeepBlue
                    ? DeepBlueAllowFraction(victimLevel, effectiveAttacker, adena, rates)
                    : 1d;
                if (allow <= 0d || random.NextDouble() >= allow)
                {
                    if (retailRate)
                        break;
                    continue;
                }

                int count = RollCount(item.Min, item.Max, AmountMultiplier(item.ItemId, amountMultiplier, rates), random);
                if (count <= 0)
                {
                    if (retailRate)
                        break;
                    continue;
                }

                var stack = new Rolled(item.ItemId, count);
                if (groupItemChance < 100)
                {
                    occurrences--;
                    if (retailRate)
                        randomDrops.Add(stack);
                }

                calculated.Add(stack);
                if (retailRate)
                    break;
            }
        }

        if (occurrences > 0 && cached != null)
            calculated.Add(cached);
        return calculated.Select(s => new DropStack(s.ItemId, s.Count)).ToList();
    }

    sealed class Rolled(int itemId, int count)
    {
        public int ItemId { get; } = itemId;
        public int Count { get; } = count;
    }

    static double AmountMultiplier(int itemId, double baseAmount, DropRates rates)
    {
        double mul = baseAmount;
        if (itemId == AdenaItemId && rates.AdenaAmountMultiplier > 0)
            mul *= rates.AdenaAmountMultiplier;
        return mul;
    }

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
}