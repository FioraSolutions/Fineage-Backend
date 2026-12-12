using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace Fineage.Game.Tests;

/// <summary>
/// Issue #1211: the Q255 tutorial pages had two sources — the tracked snapshot under
/// <c>data/mobius-quest-dialogs/scripts/quests/Q00255_Tutorial</c> and a local <c>ref/</c> checkout. The tracked
/// snapshot is the single source: it matches upstream Mobius CT0 Interlude byte for byte at the pinned commit
/// (106/106 pages), while the local checkout carries 46 pages of other wording, link spellings and image heights.
/// These tests fail when a shipped page stops being exactly the tracked snapshot with its <c>link &lt;EVENT&gt;</c>
/// verb folded, or when the generator can read the other copy again.
/// </summary>
public sealed class QuestTutorialPageSourceTests
{
    const string Script = "Q00255_Tutorial";
    const string Folder = "00255_tutorial";
    const string Snapshot = "mobius-quest-dialogs/scripts/quests/" + Script;

    /// <summary>
    /// The repository's <c>data</c> directory. The pack pages are the ones that ship, so the check runs against the
    /// source tree, not the subset of <c>data</c> a test project copies next to its assembly.
    /// </summary>
    static string? RepoData()
    {
        foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            DirectoryInfo? dir = new(Path.GetFullPath(start));
            while (dir != null)
            {
                string data = Path.Combine(dir.FullName, "data");
                if (Directory.Exists(Path.Combine(data, Snapshot)))
                    return data;
                dir = dir.Parent;
            }
        }
        return null;
    }

    static string Shipped(string data) => Path.Combine(data, "quests", Folder);

    static string SnapshotFolder(string data) => Path.Combine(data, Snapshot);

    /// <summary>Exactly what the generator writes for one page: the snapshot with <c>link X</c> folded to <c>X</c>.</summary>
    static byte[] Rendered(string snapshot) =>
        Encoding.UTF8.GetBytes(Regex.Replace(snapshot, "action=\"link ([A-Za-z0-9_-]+)\"", "action=\"$1\""));

    static string[] PagesIn(string folder) =>
        Directory.GetFiles(folder, "*.htm")
            .Select(Path.GetFileName)
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToArray()!;

    [Fact]
    public void Every_shipped_page_is_the_tracked_snapshot_with_the_link_verb_folded()
    {
        string? data = RepoData();
        if (data == null)
            return; // a published data directory carries no Mobius snapshot to compare against

        var problems = new List<string>();
        foreach (string name in PagesIn(Shipped(data)))
        {
            string source = Path.Combine(SnapshotFolder(data), name);
            if (!File.Exists(source))
            {
                problems.Add($"data/quests/{Folder}/{name}: no page of that name in the tracked snapshot");
                continue;
            }
            byte[] expected = Rendered(File.ReadAllText(source));
            byte[] actual = File.ReadAllBytes(Path.Combine(Shipped(data), name));
            if (!actual.AsSpan().SequenceEqual(expected))
                problems.Add($"data/quests/{Folder}/{name}: differs from the tracked snapshot {Script}/{name} "
                             + "(regenerate: python3 scripts/gen_t0_tutorial.py)");
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void No_shipped_page_keeps_the_raw_link_verb()
    {
        string? data = RepoData();
        if (data == null)
            return;

        var offenders = PagesIn(Shipped(data))
            .Where(p => File.ReadAllBytes(Path.Combine(Shipped(data), p)).AsSpan().IndexOf("action=\"link "u8) >= 0)
            .ToArray();
        Assert.True(offenders.Length == 0,
            "a shipped tutorial page still writes the client's link verb, which RequestTutorialLinkHtml never "
            + $"sees, so the click would select no event: {string.Join(", ", offenders)}");
    }

    [Fact]
    public void Every_shipped_page_has_a_tracked_source()
    {
        string? data = RepoData();
        if (data == null)
            return;

        var snapshotPages = PagesIn(SnapshotFolder(data)).ToHashSet(StringComparer.Ordinal);
        string[] orphans = PagesIn(Shipped(data)).Where(p => !snapshotPages.Contains(p)).ToArray();
        Assert.True(orphans.Length == 0, $"shipped without a tracked source: {string.Join(", ", orphans)}");
    }

    [Fact]
    public void The_generator_reads_only_the_tracked_snapshot()
    {
        string? data = RepoData();
        if (data == null)
            return;

        string generator = Path.GetFullPath(Path.Combine(data, "..", "scripts", "gen_t0_tutorial.py"));
        if (!File.Exists(generator))
            return;

        string text = File.ReadAllText(generator);
        // A page source is a questio accessor over the tracked snapshot, never a root candidate list walk.
        Assert.DoesNotContain("MOBIUS_QUEST_ROOT_CANDIDATES", text, StringComparison.Ordinal);
        Assert.DoesNotContain("mobius_quest_root", text, StringComparison.Ordinal);
        Assert.DoesNotContain("ref/mobius-ct0-interlude", text, StringComparison.Ordinal);
        Assert.Contains("questio.tracked_page", text, StringComparison.Ordinal);
    }
}
