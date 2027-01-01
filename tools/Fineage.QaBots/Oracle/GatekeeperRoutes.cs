using Fineage.LoadTest.Travel;

namespace Fineage.QaBots.Oracle;

public readonly record struct GatekeeperRouteMismatch(
    int GatekeeperNpcId,
    string List,
    int LocationId,
    string DestinationName,
    string Field,
    string FineageValue,
    string AcisValue);

/// <summary>
/// Compares <see cref="GatekeeperDirectory"/> (Fineage datapack) NORMAL destinations to pinned aCis teleport rows by coords + price.
/// </summary>
public sealed class GatekeeperRoutes
{
    public const int CoordTolerance = 8;

    readonly IAcisTeleportLookup _acis;

    public GatekeeperRoutes(string repoRoot) => _acis = new AcisTeleportXmlIndex(repoRoot);

    public GatekeeperRoutes(IAcisTeleportLookup acis) => _acis = acis;

    public IReadOnlyList<GatekeeperRouteMismatch> CompareToAcis(GatekeeperDirectory directory)
    {
        var mismatches = new List<GatekeeperRouteMismatch>();
        foreach (var key in EnumerateNormalKeys(directory))
        {
            if (!directory.TryDestination(key.NpcId, key.List, key.Id, out var dest))
                continue;
            int fineageFee = ReadFineageAdenaFee(directory, dest);
            mismatches.AddRange(CompareDestination(dest, fineageFee, _acis));
        }

        return mismatches;
    }

    public static IReadOnlyList<GatekeeperRouteMismatch> CompareDestination(
        TeleportDestination dest,
        int fineageAdenaFee,
        IAcisTeleportLookup acis)
    {
        var mismatches = new List<GatekeeperRouteMismatch>();
        if (fineageAdenaFee < 0)
        {
            if (!acis.TryMatchByCoords(dest.X, dest.Y, dest.Z, CoordTolerance, out _))
            {
                mismatches.Add(new(
                    dest.NpcId,
                    dest.List,
                    dest.Id,
                    dest.Name,
                    "acis_match",
                    $"{dest.X},{dest.Y},{dest.Z}",
                    "no aCis teleport row within tolerance"));
            }

            return mismatches;
        }

        if (!acis.TryMatchByCoordsAndAdenaPrice(dest.X, dest.Y, dest.Z, fineageAdenaFee, CoordTolerance, out _))
        {
            mismatches.Add(new(
                dest.NpcId,
                dest.List,
                dest.Id,
                dest.Name,
                "acis_match",
                $"{dest.X},{dest.Y},{dest.Z} fee {fineageAdenaFee}",
                "no aCis teleport row with matching coords and adena price"));
        }

        return mismatches;
    }

    public void AssertFineageMatchesAcis(GatekeeperDirectory directory)
    {
        var mismatches = CompareToAcis(directory);
        if (mismatches.Count == 0)
            return;
        string sample = string.Join(" | ", mismatches.Take(5).Select(m =>
            $"gk {m.GatekeeperNpcId} {m.List}#{m.LocationId} {m.DestinationName}: {m.Field} fineage={m.FineageValue} acis={m.AcisValue}"));
        throw new InvalidOperationException(
            $"GatekeeperRoutes: {mismatches.Count} NORMAL destination(s) diverge from aCis teleportLocations.xml. First: {sample}");
    }

    static IEnumerable<(int NpcId, string List, int Id)> EnumerateNormalKeys(GatekeeperDirectory directory)
    {
        foreach (int npcId in directory.NpcIds)
        {
            for (int id = 0; id < 64; id++)
            {
                if (directory.TryDestination(npcId, "NORMAL", id, out _))
                    yield return (npcId, "NORMAL", id);
            }
        }
    }

    public static int ReadFineageAdenaFee(GatekeeperDirectory directory, TeleportDestination dest)
    {
        string teleports = Path.Combine(directory.DataDir, "teleports.json");
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(teleports));
        foreach (var gk in doc.RootElement.GetProperty("gatekeepers").EnumerateArray())
        {
            if (gk.GetProperty("npcId").GetInt32() != dest.NpcId)
                continue;
            foreach (var list in gk.GetProperty("lists").EnumerateArray())
            {
                if (!string.Equals(list.GetProperty("type").GetString(), "NORMAL", StringComparison.OrdinalIgnoreCase))
                    continue;
                foreach (var loc in list.GetProperty("locations").EnumerateArray())
                {
                    if (loc.GetProperty("id").GetInt32() != dest.Id)
                        continue;
                    if (loc.TryGetProperty("feeItemId", out _))
                        return -1;
                    return loc.GetProperty("feeCount").GetInt32();
                }
            }
        }

        return -1;
    }
}