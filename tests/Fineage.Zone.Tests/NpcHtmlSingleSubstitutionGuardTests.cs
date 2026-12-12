using Fineage.Zone.NpcHtml;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// <c>%objectId%</c> (#1228) and the NPC name / festival / player name tokens (#1237) are expanded in exactly one
/// place: <c>NpcHtmlText.Apply</c>, called by <c>SendHtml</c>. Mobius does the same in its sender —
/// <c>Npc.showChatWindow</c> (Npc.java:1036-1038) and <c>DimensionalRiftManager.showHtmlFile</c>
/// (DimensionalRiftManager.java:430-434). A page builder that replaces one of these tokens itself is a second
/// expansion path; the string occurrence of a token inside a template is fine, replacing it is not.
/// </summary>
public sealed class NpcHtmlSingleSubstitutionGuardTests
{
    [Fact]
    public void Only_NpcHtmlText_replaces_a_sender_token()
    {
        string root = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(root, "src")))
            root = Directory.GetParent(root)?.FullName
                ?? throw new InvalidOperationException("repository root (src/) not found above " + AppContext.BaseDirectory);

        // Every token Apply owns, plus the raw spellings, so a builder cannot sidestep the constants.
        string[] tokens = [.. NpcHtmlText.OwnedTokens, "%npcname%", "%npc_name%"];

        var offenders = new List<string>();
        foreach (string file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories))
        {
            if (Path.GetFileName(file) == "NpcHtmlText.cs" || file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
                continue;
            string[] lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                foreach (string token in tokens)
                {
                    if (line.Contains($".Replace(\"{token}\"", StringComparison.Ordinal))
                        offenders.Add($"{Path.GetRelativePath(root, file)}:{i + 1} ({token})");
                }
            }
        }

        Assert.True(offenders.Count == 0,
            "a sender token is expanded outside NpcHtmlText.Apply: " + string.Join(", ", offenders));
    }
}
