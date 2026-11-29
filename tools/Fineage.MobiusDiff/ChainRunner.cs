using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace Fineage.MobiusDiff;

public sealed class ChainDiffRow
{
    public string Step { get; set; } = "";
    public string Check { get; set; } = "";
    public string Expected { get; set; } = "";
    public string Actual { get; set; } = "";
    public bool Pass { get; set; }
    public string? Note { get; set; }
}

public sealed class ChainReport
{
    public string Scenario { get; set; } = "";
    public string Category { get; set; } = "";
    public string Description { get; set; } = "";
    public string ScenePath { get; set; } = "";
    public bool Pass { get; set; }
    public int Passed { get; set; }
    public int Failed { get; set; }
    public List<ChainDiffRow> Rows { get; set; } = [];
}

/// <summary>
/// Compares a chain's committed golden with the trace a production run produced. The comparison is by name and value,
/// so a chain that grows a step or a field fails closed instead of silently checking less.
/// </summary>
public static class ChainRunner
{
    public static ChainReport Compare(ChainScene scene, string scenePath, IReadOnlyList<ChainDiffRow> produced)
    {
        var report = new ChainReport
        {
            Scenario = scene.Id,
            Category = scene.Category,
            Description = scene.Description,
            ScenePath = scenePath
        };

        foreach (var row in produced)
        {
            report.Rows.Add(row);
            if (row.Pass)
                report.Passed++;
            else
                report.Failed++;
        }

        report.Pass = report.Failed == 0;
        return report;
    }

    /// <summary>
    /// Writes the golden as the exact rows a passing run must reproduce. A refresh is only allowed from a run that
    /// already asserted Mobius values, so the golden can never be "whatever the code did today".
    /// </summary>
    public static void WriteGolden(ChainScene scene, string repoRoot, IReadOnlyList<ChainDiffRow> accepted)
    {
        if (scene.Oracle.FineageOutputUsed)
            throw new InvalidDataException(
                $"{scene.Id}: oracle says Fineage output was used; a chain golden must come from the Mobius rule");
        if (string.IsNullOrWhiteSpace(scene.Oracle.Blocker))
            throw new InvalidDataException(
                $"{scene.Id}: the missing-headless-Mobius blocker must be recorded before a golden is written");

        string path = Path.Combine(repoRoot, scene.Oracle.Golden);
        var golden = new ChainGolden
        {
            Scenario = scene.Id,
            Oracle = scene.Oracle,
            Rows = accepted.ToList()
        };
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var stream = File.Create(path);
        JsonSerializer.Serialize(stream, golden, new JsonSerializerOptions { WriteIndented = true });
        stream.WriteByte((byte)'\n');
    }

    public static ChainGolden LoadGolden(string path)
    {
        using var stream = File.OpenRead(path);
        return JsonSerializer.Deserialize<ChainGolden>(stream, ChainSceneJson.Options)
               ?? throw new InvalidDataException($"{path}: empty chain golden");
    }
}

public sealed class ChainGolden
{
    public string Scenario { get; set; } = "";
    public ChainOracle Oracle { get; set; } = new();
    public List<ChainDiffRow> Rows { get; set; } = [];
}
