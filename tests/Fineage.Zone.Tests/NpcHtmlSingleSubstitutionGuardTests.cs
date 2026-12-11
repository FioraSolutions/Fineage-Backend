using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// #1228: <c>%objectId%</c> is expanded in exactly one place, <c>NpcHtmlText.Apply</c>, called by <c>SendHtml</c>
/// (Mobius <c>Npc.insertObjectIdAndShowChatWindow</c>, Npc.java:735). A page builder that replaces the token itself is a
/// second expansion path. Other <c>%objectId%</c> occurrences are page templates, which is fine.
/// </summary>
public sealed class NpcHtmlSingleSubstitutionGuardTests
{
    [Fact]
    public void Only_NpcHtmlText_replaces_the_objectId_token()
    {
        string root = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(root, "src")))
            root = Directory.GetParent(root)?.FullName
                ?? throw new InvalidOperationException("repository root (src/) not found above " + AppContext.BaseDirectory);

        var offenders = new List<string>();
        foreach (string file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories))
        {
            if (Path.GetFileName(file) == "NpcHtmlText.cs" || file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
                continue;
            string[] lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].Contains("Replace(\"%objectId%\"", StringComparison.Ordinal)
                    || lines[i].Contains("Replace(NpcHtmlText.ObjectIdToken", StringComparison.Ordinal))
                    offenders.Add($"{Path.GetRelativePath(root, file)}:{i + 1}");
            }
        }

        Assert.True(offenders.Count == 0, "%objectId% is replaced outside NpcHtmlText.Apply: " + string.Join(", ", offenders));
    }
}
