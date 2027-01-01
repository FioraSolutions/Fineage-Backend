namespace Fineage.Zone.Drops;

public sealed class DropNpcDefinition
{
    public required int NpcId { get; init; }
    public required DropDeathDefinition Death { get; init; }
    /// <summary>aCis sweep category (id -1): each line rolls independently at kill when spoiled.</summary>
    public DropSpoilDefinition? Spoil { get; init; }
}

public sealed class DropDeathDefinition
{
    /// <summary>aCis <c>DropCategory</c> rows (non-sweep); at most one item per category per death roll.</summary>
    public required IReadOnlyList<DropCategoryDefinition> Categories { get; init; }
}

public sealed class DropCategoryDefinition
{
    public required int CategoryId { get; init; }
    public required IReadOnlyList<DropItemDefinition> Drops { get; init; }

    public long CategoryChanceSum()
    {
        long sum = 0;
        foreach (var drop in Drops)
            sum += (long)Math.Max(0, drop.Chance);
        return sum;
    }
}

public sealed class DropSpoilDefinition
{
    public required IReadOnlyList<DropItemDefinition> Drops { get; init; }
}

/// <summary>Mobius-style event groups (percent weights); not used for NPC base drops.</summary>
public sealed class DropGroupDefinition
{
    public required double Chance { get; init; }
    public required IReadOnlyList<DropItemDefinition> Items { get; init; }
}

public sealed class DropItemDefinition
{
    public required int ItemId { get; init; }
    public required int Min { get; init; }
    public required int Max { get; init; }
    /// <summary>aCis permyriad weight on <see cref="DropRoller.MaxChance"/> scale.</summary>
    public required double Chance { get; init; }
}