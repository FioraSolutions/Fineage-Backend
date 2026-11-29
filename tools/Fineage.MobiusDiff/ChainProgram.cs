using System.Text.Json;
using Fineage.Game;
using Fineage.Zone.Npcs;

namespace Fineage.MobiusDiff;

/// <summary>CLI for the progression/economy chains (#982). Separate from the AI and formula harnesses.</summary>
public static class ChainProgram
{
    public static async Task<int> RunAsync(string root, string[] args)
    {
        bool all = false;
        bool refresh = false;
        string? scenePath = null;
        string reportDir = Path.Combine(root, "local-logs", "chain-diff");

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--chain-all":
                    all = true;
                    break;
                case "--chain-scene":
                    scenePath = args[++i];
                    break;
                case "--refresh-chain-golden":
                    refresh = true;
                    break;
                case "--chain-report-dir":
                    reportDir = args[++i];
                    break;
                default:
                    throw new ArgumentException($"Unknown chain argument '{args[i]}'. Use --help.");
            }
        }

        string directory = Path.Combine(root, "tools", "Fineage.MobiusDiff", "scenes", "chains");
        var paths = all
            ? Directory.GetFiles(directory, "*.json")
                .Where(f => !string.Equals(Path.GetFileName(f), "manifest.json", StringComparison.Ordinal))
                .OrderBy(f => f, StringComparer.Ordinal)
                .ToArray()
            : scenePath != null
                ? [Path.GetFullPath(scenePath)]
                : throw new ArgumentException("Pass --chain-all or --chain-scene <path>.");

        if (paths.Length == 0)
            throw new InvalidDataException($"No chain scenes under {directory}.");

        var game = GameData.LoadDefault();
        var npcs = NpcCatalog.LoadDefault();
        Directory.CreateDirectory(reportDir);

        int failed = 0;
        foreach (string path in paths)
        {
            var scene = ChainSceneJson.Load(path);
            var produced = await ChainProbe.RunAsync(scene, game, npcs);
            var report = ChainRunner.Compare(scene, path, produced);
            WriteReport(reportDir, path, report);
            if (refresh && report.Pass)
            {
                ChainRunner.WriteGolden(scene, root, report.Rows);
            }
            else if (refresh)
            {
                Console.Error.WriteLine($"{scene.Id}: golden not refreshed because the run is not green");
                failed++;
                continue;
            }

            Console.WriteLine($"{scene.Id}: {(report.Pass ? "PASS" : "FAIL")} {report.Passed}/{report.Rows.Count}");
            if (!report.Pass)
            {
                failed++;
                foreach (var row in report.Rows.Where(r => !r.Pass).Take(10))
                    Console.WriteLine($"  {row.Step}/{row.Check}: expected {row.Expected}, actual {row.Actual}");
            }
        }

        Console.WriteLine(failed == 0
            ? $"chain-diff: {paths.Length} scene(s) PASS"
            : $"chain-diff: {failed} scene(s) FAILED");
        return failed == 0 ? 0 : 1;
    }

    static void WriteReport(string reportDir, string scenePath, ChainReport report)
    {
        string name = Path.GetFileNameWithoutExtension(scenePath);
        File.WriteAllText(Path.Combine(reportDir, name + ".json"),
            JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));

        var md = new System.Text.StringBuilder();
        md.Append("# ").Append(report.Scenario).Append('\n').Append('\n');
        md.Append(report.Description).Append('\n').Append('\n');
        md.Append(report.Pass ? "**PASS**" : "**FAIL**").Append(" — ")
            .Append(report.Passed).Append('/').Append(report.Rows.Count).Append(" checks\n\n");
        md.Append("| Step | Check | Expected | Actual | Pass |\n|---|---|---|---|---|\n");
        foreach (var row in report.Rows)
            md.Append("| ").Append(row.Step).Append(" | ").Append(row.Check).Append(" | ")
                .Append(row.Expected).Append(" | ").Append(row.Actual).Append(" | ")
                .Append(row.Pass ? "yes" : "**no**").Append(" |\n");
        File.WriteAllText(Path.Combine(reportDir, name + ".md"), md.ToString());
    }
}
