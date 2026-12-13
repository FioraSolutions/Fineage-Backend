using Fineage.Zone.Npcs;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// #1254: Mobius keeps <c>Creature._lethalable = true</c> (<c>Creature.java:247</c>) and clears it only where an AI
/// script or a boss class does (<c>NonLethalableNpcs.java:47</c>, <c>RaidBoss.java:50</c>, <c>GrandBoss.java:46</c>).
/// Fineage transcribes the value into <c>data/npcs.json</c>, so every row has to carry it. A row without the flag is a
/// broken transcription: it must refuse to load naming the npc and the file instead of reading as lethalable.
/// </summary>
public sealed class NpcLethalableDataTests
{
    const string DataFile = NpcCatalog.FileName;

    static string WriteCatalog(string directory, string npcJson)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, DataFile);
        File.WriteAllText(path, "{\n  \"source\": \"test\",\n  \"npcs\": [\n" + npcJson + "\n  ]\n}\n");
        return path;
    }

    /// <summary>A row that is valid in every other respect, so only the lethalable flag can be the cause.</summary>
    static string Row(string extra = "") =>
        "    {\n" +
        "      \"npcId\": 20022,\n" +
        "      \"name\": \"Misery Skeleton\",\n" +
        "      \"type\": \"Monster\",\n" +
        "      \"level\": 20,\n" +
        "      \"hp\": 500,\n" +
        "      \"mp\": 100,\n" +
        "      \"runSpeed\": 80,\n" +
        "      \"walkSpeed\": 40,\n" +
        "      \"attackable\": true,\n" +
        "      \"aggressive\": false,\n" +
        "      \"collisionRadius\": 12,\n" +
        "      \"collisionHeight\": 30" + extra + "\n" +
        "    }";

    [Fact]
    public void A_row_without_lethalable_refuses_to_load_naming_the_npc_and_the_file()
    {
        var dir = Path.Combine(Path.GetTempPath(), "npcs-lethalable-" + Guid.NewGuid().ToString("N"));
        try
        {
            var path = WriteCatalog(dir, Row());

            var error = Assert.Throws<InvalidDataException>(() => NpcCatalog.Load(dir));

            Assert.Contains("npc 20022", error.Message, StringComparison.Ordinal);
            Assert.Contains(DataFile, error.Message, StringComparison.Ordinal);
            Assert.Contains("lethalable", error.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(path, error.Message, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void An_explicit_false_is_read_and_is_not_a_missing_flag()
    {
        var dir = Path.Combine(Path.GetTempPath(), "npcs-lethalable-" + Guid.NewGuid().ToString("N"));
        try
        {
            WriteCatalog(dir, Row(",\n      \"lethalable\": false"));

            var catalog = NpcCatalog.Load(dir);

            Assert.False(catalog.Get(20022).Lethalable);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void An_explicit_true_is_read_as_lethalable()
    {
        var dir = Path.Combine(Path.GetTempPath(), "npcs-lethalable-" + Guid.NewGuid().ToString("N"));
        try
        {
            WriteCatalog(dir, Row(",\n      \"lethalable\": true"));

            var catalog = NpcCatalog.Load(dir);

            Assert.True(catalog.Get(20022).Lethalable);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary>
    /// The committed file is data, not a fixture: every row must say which it is, so a regen that forgets the pass
    /// (or a hand-added row) is caught here rather than at the first Lethal roll.
    /// </summary>
    [Fact]
    public void Every_committed_npc_row_carries_the_lethalable_flag()
    {
        string dataDir = Fineage.Game.GameData.FindDataDirectory(AppContext.BaseDirectory)!;
        var path = Path.Combine(dataDir, DataFile);
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));

        var missing = new List<int>();
        foreach (var row in doc.RootElement.GetProperty("npcs").EnumerateArray())
        {
            if (!row.TryGetProperty("lethalable", out _))
                missing.Add(row.GetProperty("npcId").GetInt32());
        }

        Assert.True(missing.Count == 0, $"{DataFile} rows without lethalable: {string.Join(", ", missing.Take(20))}");
    }
}
