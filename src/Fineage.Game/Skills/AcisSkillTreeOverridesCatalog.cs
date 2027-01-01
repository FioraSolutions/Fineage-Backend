using System.Text.Json;

namespace Fineage.Game.Skills;

/// <summary>
/// aCis Interlude C6 skill-tree rows applied on top of <see cref="SkillTreeCatalog"/> when the bulk import
/// cannot express a grant (or must be pinned independently). Source: <c>data/acis-skill-tree-overrides.json</c>.
/// </summary>
public sealed class AcisSkillTreeOverridesCatalog
{
    public const string FileName = "acis-skill-tree-overrides.json";

    static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    AcisSkillTreeOverridesCatalog(IReadOnlyList<OverrideRow> rows) => Rows = rows;

    public IReadOnlyList<OverrideRow> Rows { get; }

    public static AcisSkillTreeOverridesCatalog Empty { get; } = new([]);

    public static AcisSkillTreeOverridesCatalog Load(string path)
    {
        if (!File.Exists(path))
            return Empty;
        try
        {
            return Parse(File.ReadAllText(path), path);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"Could not read {path}.", ex);
        }
    }

    public static AcisSkillTreeOverridesCatalog Parse(string json, string? source = null)
    {
        ArgumentNullException.ThrowIfNull(json);
        string where = source ?? FileName;
        var file = JsonSerializer.Deserialize<FileDto>(json, JsonOptions)
            ?? throw new InvalidDataException($"{where} was empty.");

        var rows = new List<OverrideRow>();
        foreach (var row in file.Rows ?? [])
        {
            if (row.ClassId < 0 || row.SkillId <= 0 || row.Level <= 0 || row.GetLevel < 1)
                throw new InvalidDataException($"{where} has an invalid override row.");
            rows.Add(new OverrideRow(
                row.ClassId,
                new SkillTreeEntry(
                    row.SkillId,
                    row.Level,
                    row.GetLevel,
                    row.AutoGet,
                    row.LearnedByNpc,
                    row.LevelUpSp)));
        }

        return new AcisSkillTreeOverridesCatalog(rows);
    }

    public SkillTreeCatalog Apply(SkillTreeCatalog catalog, string? source = FileName)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        if (Rows.Count == 0)
            return catalog;

        var treeByClass = catalog.Trees.ToDictionary(t => t.ClassId, t => t.Skills.ToDictionary(s => (s.SkillId, s.Level)));
        foreach (var row in Rows)
        {
            var entry = row.Entry;
            if (!treeByClass.TryGetValue(row.ClassId, out var skills))
            {
                treeByClass[row.ClassId] = new Dictionary<(int, int), SkillTreeEntry>
                {
                    [(entry.SkillId, entry.Level)] = entry
                };
                continue;
            }

            skills[(entry.SkillId, entry.Level)] = entry;
        }

        var merged = treeByClass
            .OrderBy(kv => kv.Key)
            .Select(kv => new ClassSkillTree(
                kv.Key,
                kv.Value.OrderBy(e => e.Key).Select(e => e.Value).ToList()))
            .ToList();

        return SkillTreeCatalog.FromTrees(merged);
    }

    public readonly record struct OverrideRow(int ClassId, SkillTreeEntry Entry);

    sealed class FileDto
    {
        public List<RowDto>? Rows { get; set; }
    }

    sealed class RowDto
    {
        public int ClassId { get; set; }
        public int SkillId { get; set; }
        public int Level { get; set; }
        public int GetLevel { get; set; }
        public bool AutoGet { get; set; }
        public bool LearnedByNpc { get; set; }
        public int LevelUpSp { get; set; }
    }
}