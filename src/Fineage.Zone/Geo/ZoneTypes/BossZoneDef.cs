using Fineage.Zone.Geo;

namespace Fineage.Zone.Geo.ZoneTypes;

/// <summary>One applied aCis <c>BossZone</c> row from zone-types.json (shape + stats).</summary>
public sealed class BossZoneDef
{
    public required ZoneShape Shape { get; init; }
    public int ZoneId => Shape.Id;
    /// <summary>aCis <c>InvadeTime</c> stat in milliseconds; 0 when absent (open zone, no entry checks).</summary>
    public int InvadeTimeMs { get; init; }
    public int? OustX { get; init; }
    public int? OustY { get; init; }
    public int? OustZ { get; init; }

    /// <summary>aCis <c>BossZone.java</c> L106–109: all three oust coords must be non-zero to use fixed oust.</summary>
    public bool HasFixedOust =>
        OustX is > 0 && OustY is > 0 && OustZ is > 0;

    public bool Contains(int x, int y, int z) => Shape.Contains(x, y, z);
}