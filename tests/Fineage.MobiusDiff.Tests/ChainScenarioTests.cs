using Fineage.Game;
using Fineage.MobiusDiff;
using Fineage.Zone.Npcs;
using Xunit;

namespace Fineage.MobiusDiff.Tests;

/// <summary>
/// The progression/economy chains of #982: every committed scene under <c>scenes/chains/</c> runs against a fresh
/// in-memory zone world and must reproduce its committed Mobius golden row for row. A chain is not a recorded trace
/// of today's code — each expected value is traced to the pinned Mobius CT0 rule, and a refusal step additionally
/// asserts the code, the SystemMessage line the player saw and the refusal journal record, so a silent return cannot
/// pass.
/// </summary>
public sealed class ChainScenarioTests
{
    static readonly string Root = RepoPaths.FindRoot();
    static readonly GameData Data = GameData.LoadDefault();
    static readonly NpcCatalog Npcs = NpcCatalog.LoadDefault();

    static string ScenesDir => Path.Combine(Root, "tools", "Fineage.MobiusDiff", "scenes", "chains");

    static string[] ScenePaths() =>
        Directory.Exists(ScenesDir)
            ? Directory.GetFiles(ScenesDir, "*.json")
                .Where(f => !string.Equals(Path.GetFileName(f), "manifest.json", StringComparison.Ordinal))
                .OrderBy(f => f, StringComparer.Ordinal)
                .ToArray()
            : [];

    [Fact]
    public void The_chain_catalogue_is_not_empty()
    {
        // A missing directory would make the theory below expand to zero cases and pass silently.
        var paths = ScenePaths();
        Assert.True(paths.Length >= 7, $"expected the #982 chains under {ScenesDir}, found {paths.Length}");
    }

    [Theory]
    [MemberData(nameof(Scenes))]
    public async Task Chain_reproduces_its_mobius_golden(string scenePath)
    {
        var scene = ChainSceneJson.Load(scenePath);
        string goldenPath = Path.Combine(Root, scene.Oracle.Golden);
        Assert.True(File.Exists(goldenPath),
            $"{scene.Id}: golden '{scene.Oracle.Golden}' is committed next to its scene");
        var golden = ChainRunner.LoadGolden(goldenPath);
        Assert.Equal(scene.Id, golden.Scenario);

        // The oracle must never claim Fineage produced its numbers: a golden written from the code under test proves
        // nothing. It also has to name why a headless Mobius run was not the source.
        Assert.False(scene.Oracle.FineageOutputUsed, $"{scene.Id}: oracle used Fineage output");
        Assert.False(string.IsNullOrWhiteSpace(scene.Oracle.Blocker), $"{scene.Id}: oracle records no blocker");
        Assert.NotEmpty(scene.Oracle.Sources);

        var produced = await ChainProbe.RunAsync(scene, Data, Npcs);

        Assert.Equal(golden.Rows.Count, produced.Count);
        for (int i = 0; i < produced.Count; i++)
        {
            var want = golden.Rows[i];
            var got = produced[i];
            Assert.True(got.Pass,
                $"{scene.Id}/{want.Step}/{want.Check}: expected '{want.Expected}', actual '{got.Actual}'");
            Assert.Equal(want.Step, got.Step);
            Assert.Equal(want.Check, got.Check);
            // The golden's expected value is the Mobius-traced one; the probe must re-derive exactly it.
            Assert.Equal(want.Expected, got.Expected);
            Assert.Equal(want.Pass, got.Pass);
        }
    }

    public static TheoryData<string> Scenes()
    {
        var data = new TheoryData<string>();
        foreach (string path in ScenePaths())
            data.Add(path);
        return data;
    }
}
