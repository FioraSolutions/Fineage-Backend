using System.Collections.Frozen;
using System.Text.Json;
using Fineage.Game.Services;

namespace Fineage.Game.Skills;

/// <summary>
/// aCis <c>L2Skill.checkCondition</c> / <c>target</c> set values that are not expressed as XML <c>&lt;cond&gt;</c>
/// (Mobius mirrored some of these as <c>castCondition</c>; PR A removes those and applies Java gates here).
/// </summary>
public sealed class AcisSkillJavaCastGatesCatalog
{
    public const string FileName = "acis-skill-java-cast-gates.json";

    static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public FrozenSet<int> UndeadTargetSkillIds { get; init; } = FrozenSet<int>.Empty;
    public FrozenSet<int> AuraUndeadTargetSkillIds { get; init; } = FrozenSet<int>.Empty;

    public bool RequiresUndeadTarget(int skillId) => UndeadTargetSkillIds.Contains(skillId);
    public bool RequiresAuraUndead(int skillId) => AuraUndeadTargetSkillIds.Contains(skillId);

    public static AcisSkillJavaCastGatesCatalog LoadDefault()
    {
        var path = TeleportCatalog.FindFile(FileName)
            ?? throw new FileNotFoundException($"Could not find data/{FileName}.");
        return Parse(File.ReadAllText(path), path);
    }

    public static AcisSkillJavaCastGatesCatalog Parse(string json, string source = FileName)
    {
        var dto = JsonSerializer.Deserialize<Dto>(json, JsonOptions)
            ?? throw new InvalidDataException($"{source} was empty.");
        return new AcisSkillJavaCastGatesCatalog
        {
            UndeadTargetSkillIds = (dto.UndeadTargetSkillIds ?? []).ToFrozenSet(),
            AuraUndeadTargetSkillIds = (dto.AuraUndeadTargetSkillIds ?? []).ToFrozenSet()
        };
    }

    sealed class Dto
    {
        public int[]? UndeadTargetSkillIds { get; set; }
        public int[]? AuraUndeadTargetSkillIds { get; set; }
    }
}