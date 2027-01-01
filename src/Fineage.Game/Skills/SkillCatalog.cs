using System.Collections.Frozen;
using System.Text.Json;
using Fineage.Game.RequiredData;

namespace Fineage.Game.Skills;

public sealed class SkillCatalog
{
    public const string FileName = "skills.json";

    static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    readonly FrozenDictionary<int, SkillDefinition> _byId;
    IReadOnlyList<(int SkillId, int? ZoneId, string Raw)>? _zoneIds;

    SkillCatalog(IReadOnlyList<SkillDefinition> skills, string source)
    {
        Skills = skills;
        Source = source;
        _byId = skills.ToFrozenDictionary(static skill => skill.SkillId);
    }

    public IReadOnlyList<SkillDefinition> Skills { get; }

    /// <summary>The catalog file the rows came from, so a data error can name it (never a bare "skills").</summary>
    public string Source { get; }

    /// <summary>
    /// Every <c>&lt;player insideZoneId="N"/&gt;</c> in this catalog as (skill id, zone id, raw text), in row order.
    /// Built once: the cast-condition trees never change after load, and the boot zone check walks this list instead
    /// of re-traversing every skill.
    /// </summary>
    public IReadOnlyList<(int SkillId, int? ZoneId, string Raw)> InsideZoneIds
    {
        get
        {
            if (_zoneIds != null)
                return _zoneIds;
            var found = new List<(int, int?, string)>();
            foreach (var skill in Skills)
            {
                foreach (var block in skill.CastConditionBlocks)
                {
                    foreach (var (id, raw) in SkillCastConditionZones.InsideZoneIds(block.Condition))
                        found.Add((skill.SkillId, id, raw));
                }
            }
            return _zoneIds = found;
        }
    }

    public SkillDefinition? Find(int skillId) => _byId.TryGetValue(skillId, out var skill) ? skill : null;

    /// <summary>
    /// Required skill row. Missing id throws <see cref="RequiredDataException"/> naming
    /// <c>skills.json</c> — never a silent null.
    /// </summary>
    public SkillDefinition Require(int skillId) =>
        Required.RequireValue(
            RequiredDataKind.Skill,
            skillId,
            Find(skillId),
            $"skill {skillId} is missing from {FileName}");

    /// <summary>Test/catalog helper: same rows as <paramref name="catalog"/> with listed skills replaced by id.</summary>
    public static SkillCatalog WithOverrides(SkillCatalog catalog, params SkillDefinition[] overrides)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        var byId = catalog.Skills.ToDictionary(static s => s.SkillId);
        foreach (var skill in overrides ?? [])
            byId[skill.SkillId] = skill;
        return new SkillCatalog(byId.Values.ToList(), catalog.Source + "+override");
    }

    public static SkillCatalog Load(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException($"Skill datapack not found: {path}", path);
        try
        {
            return Parse(File.ReadAllText(path), path);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"Could not read {path}.", ex);
        }
    }

    public static SkillCatalog Parse(string json, string? source = null)
    {
        ArgumentNullException.ThrowIfNull(json);
        string where = source ?? FileName;
        var file = JsonSerializer.Deserialize<SkillFileDto>(json, JsonOptions)
            ?? throw new InvalidDataException($"{where} was empty.");

        var skills = new List<SkillDefinition>();
        var seen = new HashSet<int>();
        foreach (var row in file.Skills ?? [])
        {
            if (row.SkillId <= 0)
                throw new InvalidDataException($"{where} has a skill id that is not positive.");
            if (!seen.Add(row.SkillId))
                throw new InvalidDataException($"{where} repeats skill id {row.SkillId}.");
            if (string.IsNullOrWhiteSpace(row.Name))
                throw new InvalidDataException($"{where} skill {row.SkillId} needs a name.");
            if (row.LevelData == null || row.LevelData.Count == 0)
                throw new InvalidDataException($"{where} skill {row.SkillId} has no levelData.");
            if (row.HitTimeMs != null)
                throw new InvalidDataException(
                    $"{where} skill {row.SkillId} has a top-level hitTimeMs; hit time is per rank in levelData[].hitTimeMs (scripts/sync_skill_defs_from_mobius.py --cast-times).");

            var levels = new SkillLevelData[row.LevelData.Count]; for (int i = 0; i < row.LevelData.Count; i++)
            {
                var levelRow = row.LevelData[i];
                int level = levelRow.Level == 0 ? i + 1 : levelRow.Level;
                int abnormalLevel = levelRow.AbnormalLevel ?? 1;
                levels[i] = new SkillLevelData(
                    level,
                    Math.Max(0, levelRow.MpConsume),
                    Math.Max(0, levelRow.Power),
                    abnormalLevel,
                    Math.Max(0, levelRow.MagicLevel),
                    Math.Max(0, levelRow.MpInitialConsume),
                    Math.Max(0, levelRow.ItemConsumeId),
                    Math.Max(0, levelRow.ItemConsumeCount),
                    Math.Max(0, levelRow.HpConsume))
                {
                    AbsorbPart = levelRow.AbsorbPart,
                    AbsorbAbs = Math.Max(0, levelRow.AbsorbAbs),
                    ReuseDelayMs = levelRow.ReuseDelayMs,
                    HitTimeMs = levelRow.HitTimeMs
                        ?? throw Fineage.Game.RequiredData.Required.Missing(Fineage.Game.RequiredData.RequiredDataKind.Skill, row.SkillId,
                            $"{where} skill {row.SkillId} level {level} has no hitTimeMs (import it: scripts/sync_skill_defs_from_mobius.py --cast-times)"),
                    CoolTimeMs = levelRow.CoolTimeMs
                        ?? throw Fineage.Game.RequiredData.Required.Missing(Fineage.Game.RequiredData.RequiredDataKind.Skill, row.SkillId,
                            $"{where} skill {row.SkillId} level {level} has no coolTimeMs (import it: scripts/sync_skill_defs_from_mobius.py --cast-times)"),
                    Extractable = (levelRow.Extractable ?? [])
                        .Select(g => new ExtractableGroup(
                            (g.Items ?? [])
                                .Where(it => it.Id > 0 && it.Count > 0)
                                .Select(it => new ExtractableItem(it.Id, it.Count))
                                .ToList(),
                            Math.Max(0, g.Chance)))
                        .Where(g => g.Items.Count > 0)
                        .ToList()
                };
            }

            var (affectScalar, affectLevels) = ParseAffectRange(row.AffectRange);
            var (activateScalar, activateLevels) = ParseActivateRate(row.ActivateRate, row.SkillId);
            var (effectScalar, effectLevels) = ParseEffectPower(row.EffectPower, row.SkillId);

            skills.Add(new SkillDefinition(
                row.SkillId,
                row.Name.Trim(),
                row.Passive,
                (row.OperateType ?? "A1").Trim(),
                (row.TargetType ?? "ONE").Trim(),
                Math.Max(0, row.CastRange),
                Math.Max(0, row.ReuseDelayMs),
                Math.Max(0, row.AbnormalTimeSeconds),
                row.IsDebuff,
                levels)
            {
                MagicType = Math.Clamp(row.MagicType, 0, 2),
                EffectRange = Math.Max(0, row.EffectRange),
                AffectRange = affectLevels.Length > 0 ? 0 : affectScalar,
                AffectRangeLevels = affectLevels,
                AbnormalType = (row.AbnormalType ?? "").Trim(),
                AbnormalVisualEffect = (row.AbnormalVisualEffect ?? "").Trim(),
                Trait = (row.Trait ?? "").Trim().ToUpperInvariant(),
                ActivateRate = activateScalar,
                ActivateRateLevels = activateLevels,
                LvlBonusRate = row.LvlBonusRate <= 0 ? 1 : row.LvlBonusRate,
                BasicProperty = (row.BasicProperty ?? "").Trim().ToUpperInvariant(),
                LevelDepend = row.LevelDepend,
                IgnoreResists = row.IgnoreResists,
                Element = (row.Element ?? "").Trim().ToUpperInvariant(),
                EffectType = (row.EffectType ?? "").Trim().ToUpperInvariant(),
                EffectPower = effectScalar,
                EffectPowerLevels = effectLevels,
                LandEffectTemplates = ReadLandEffectTemplates(row.LandEffectTemplates),
                EffectPoints = row.EffectPoint is { Count: > 0 } ep ? ep : [],
                UsingKinds = (row.UsingKinds ?? []).Where(k => !string.IsNullOrWhiteSpace(k)).Select(k => k.Trim().ToUpperInvariant()).ToArray(),
                CastConditionBlocks = ReadCastConditionBlocks(row),
                PlayerConditions = ReadPlayerConditions(row),
                ChannelingTickMs = row.ChannelingTickInterval > 0 ? row.ChannelingTickInterval * 1000 : 0,
                MpPerChanneling = Math.Max(0, row.MpPerChanneling),
                ChannelingSkillId = Math.Max(0, row.ChannelingSkillId),
                CanBeDispeled = row.CanBeDispeled,
                StaticHitTime = row.StaticHitTime,
                StaticReuse = row.StaticReuse,
                AcisSkillType = (row.AcisSkillType ?? "").Trim().ToUpperInvariant(),
                CanBeReflected = row.CanBeReflected,
                AcisCastRange = row.AcisCastRange,
                MaxNegatedEffects = row.MaxNegatedEffects ?? 5,
            });
        }

        var reflectErrors = AcisSkillReflectMetadata.CollectValidationErrors(skills);
        if (reflectErrors.Count > 0)
        {
            throw new InvalidDataException(
                $"{where} aCis skill reflect metadata invalid: {string.Join("; ", reflectErrors.Take(8))}"
                + (reflectErrors.Count > 8 ? $" … and {reflectErrors.Count - 8} more" : ""));
        }

        var drainErrors = AcisDrainMetadata.CollectValidationErrors(skills);
        if (drainErrors.Count > 0)
        {
            throw new InvalidDataException(
                $"{where} aCis DRAIN absorb metadata invalid: {string.Join("; ", drainErrors.Take(8))}"
                + (drainErrors.Count > 8 ? $" … and {drainErrors.Count - 8} more" : ""));
        }

        var mdotCatalog = SkillMdotCatalog.LoadDefault();
        var mdotErrors = AcisSkillMdotMetadata.CollectValidationErrors(skills, mdotCatalog);
        if (mdotErrors.Count > 0)
        {
            throw new InvalidDataException(
                $"{where} aCis ManaDamOverTime metadata invalid: {string.Join("; ", mdotErrors.Take(8))}"
                + (mdotErrors.Count > 8 ? $" … and {mdotErrors.Count - 8} more" : ""));
        }

        var castCondErrors = SkillCastConditionSchema.CollectValidationErrors(skills);
        if (castCondErrors.Count > 0)
        {
            throw new InvalidDataException(
                $"{where} castCondition schema invalid: {string.Join("; ", castCondErrors.Take(8))}"
                + (castCondErrors.Count > 8 ? $" … and {castCondErrors.Count - 8} more" : ""));
        }

        return new SkillCatalog(skills, where);
    }


    static IReadOnlyList<SkillCastConditionBlock> ReadCastConditionBlocks(SkillDto row)
    {
        if (row.CastConditionBlocks is { Count: > 0 })
        {
            var blocks = new List<SkillCastConditionBlock>(row.CastConditionBlocks.Count);
            foreach (var b in row.CastConditionBlocks)
            {
                if (b.Condition is not { ValueKind: JsonValueKind.Object } condEl)
                    continue;
                var cond = SkillCastCondition.Parse(condEl);
                if (cond is null)
                    continue;
                blocks.Add(new SkillCastConditionBlock
                {
                    MsgId = b.MsgId > 0 ? b.MsgId : SkillCastConditionBlock.DefaultMsgId,
                    AddSkillName = b.AddSkillName,
                    Condition = cond
                });
            }

            return blocks;
        }

        if (row.CastCondition is { ValueKind: JsonValueKind.Object } legacy)
        {
            var cond = SkillCastCondition.Parse(legacy);
            if (cond is null)
                return [];
            return
            [
                new SkillCastConditionBlock
                {
                    MsgId = SkillCastConditionBlock.DefaultMsgId,
                    AddSkillName = true,
                    Condition = cond
                }
            ];
        }

        return [];
    }

    static IReadOnlyList<AcisLandEffectTemplate> ReadLandEffectTemplates(List<LandEffectTemplateDto>? rows)
    {
        if (rows is not { Count: > 0 })
            return [];
        var list = new List<AcisLandEffectTemplate>(rows.Count);
        foreach (var row in rows)
        {
            string name = (row.Name ?? "").Trim();
            if (name.Length == 0)
                continue;
            list.Add(new AcisLandEffectTemplate(
                name,
                row.RawEffectPower,
                row.RawEffectType,
                row.ResolvedEffectPower,
                string.IsNullOrWhiteSpace(row.ResolvedEffectType) ? null : row.ResolvedEffectType.Trim().ToUpperInvariant()));
        }
        return list;
    }

    static (int Scalar, int[] Levels) ParseEffectPower(JsonElement raw, int skillId)
    {
        if (raw.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
            return (0, []);
        if (raw.ValueKind == JsonValueKind.Number)
            return (raw.GetInt32(), []);
        if (raw.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException(
                $"skills.json skill {skillId} effectPower must be a number or array, got {raw.ValueKind}.");
        var levels = new int[raw.GetArrayLength()];
        int i = 0;
        foreach (var item in raw.EnumerateArray())
            levels[i++] = item.GetInt32();
        if (levels.Length == 0)
            return (0, []);
        return levels.All(v => v == levels[0]) ? (levels[0], []) : (levels[0], levels);
    }

    static (int Scalar, int[] Levels) ParseActivateRate(JsonElement raw, int skillId)
    {
        if (raw.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
            return (0, []);
        if (raw.ValueKind == JsonValueKind.Number)
            return (raw.GetInt32(), []);
        if (raw.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException(
                $"skills.json skill {skillId} activateRate must be a number or array, got {raw.ValueKind}.");
        var levels = new int[raw.GetArrayLength()];
        int i = 0;
        foreach (var item in raw.EnumerateArray())
            levels[i++] = item.GetInt32();
        if (levels.Length == 0)
            return (0, []);
        return levels.All(v => v == levels[0]) ? (levels[0], []) : (levels[0], levels);
    }

    static (int Scalar, int[] Levels) ParseAffectRange(JsonElement? raw)
    {
        if (raw is null or { ValueKind: JsonValueKind.Undefined or JsonValueKind.Null })
            return (0, []);
        var el = raw.Value;
        if (el.ValueKind == JsonValueKind.Number)
            return (Math.Max(0, el.GetInt32()), []);
        if (el.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException($"skills.json skill affectRange must be a number or array, got {el.ValueKind}.");
        var levels = new int[el.GetArrayLength()];
        int i = 0;
        foreach (var item in el.EnumerateArray())
            levels[i++] = Math.Max(0, item.GetInt32());
        return (0, levels);
    }

    static SkillPlayerCondition[] ReadPlayerConditions(SkillDto row)
    {
        var list = new List<SkillPlayerCondition>();
        foreach (var c in row.PlayerConditions ?? [])
        {
            string type = (c.Type ?? "").Trim();
            if (type.Length == 0)
                continue;
            string arg = (c.Element ?? "").Trim();
            if (string.IsNullOrEmpty(arg) && c.SkillId > 0)
                arg = c.SkillId.ToString();
            int value = c.Value > 0 ? c.Value : c.Level;
            list.Add(new SkillPlayerCondition(type, arg, value));
        }
        return list.Count > 0 ? list.ToArray() : [];
    }

    sealed class SkillFileDto
    {
        public List<SkillDto>? Skills { get; set; }
    }

    sealed class SkillDto
    {
        public int SkillId { get; set; }
        public string? Name { get; set; }
        public bool Passive { get; set; }
        public string? OperateType { get; set; }
        public string? TargetType { get; set; }
        public int CastRange { get; set; }
        public int? HitTimeMs { get; set; }
        public int ReuseDelayMs { get; set; }
        public int AbnormalTimeSeconds { get; set; }
        public bool IsDebuff { get; set; }
        public bool CanBeDispeled { get; set; } = true;
        public string? AbnormalType { get; set; }
        public string? AbnormalVisualEffect { get; set; }
        public string? Trait { get; set; }
        public JsonElement ActivateRate { get; set; }
        public int LvlBonusRate { get; set; } = 1;
        public string? BasicProperty { get; set; }
        public int? LevelDepend { get; set; }
        public bool IgnoreResists { get; set; }
        /// <summary>aCis <c>L2Skill.getElement()</c> name (WIND, WATER, …).</summary>
        public string? Element { get; set; }
        public string? EffectType { get; set; }
        public JsonElement EffectPower { get; set; }
        public List<LandEffectTemplateDto>? LandEffectTemplates { get; set; }
        public int MagicType { get; set; }
        public int EffectRange { get; set; }
        public JsonElement? AffectRange { get; set; }
        /// <summary>Mobius <c>effectPoint</c>: a scalar row, or the per-level table expanded to a list.</summary>
        public List<int>? EffectPoint { get; set; }
        /// <summary>Mobius <c>&lt;cond msgId="113"&gt;&lt;using kind=".."/&gt;</c> weapon gate.</summary>
        public List<string>? UsingKinds { get; set; }
        public JsonElement CastCondition { get; set; }
        public List<CastConditionBlockDto>? CastConditionBlocks { get; set; }
        public int ChannelingTickInterval { get; set; }
        public int MpPerChanneling { get; set; }
        public int ChannelingSkillId { get; set; }
        public bool StaticHitTime { get; set; }
        public bool StaticReuse { get; set; }
        public string? AcisSkillType { get; set; }
        public bool CanBeReflected { get; set; } = true;
        public int? MaxNegatedEffects { get; set; }
        public int AcisCastRange { get; set; } = -1;
        public List<PlayerConditionDto>? PlayerConditions { get; set; }
        public List<LevelDto>? LevelData { get; set; }
    }

    sealed class CastConditionBlockDto
    {
        public int MsgId { get; set; } = SkillCastConditionBlock.DefaultMsgId;
        public bool AddSkillName { get; set; }
        public JsonElement Condition { get; set; }
    }

    sealed class LandEffectTemplateDto
    {
        public string? Name { get; set; }
        public string? RawEffectPower { get; set; }
        public string? RawEffectType { get; set; }
        public int? ResolvedEffectPower { get; set; }
        public string? ResolvedEffectType { get; set; }
    }

    sealed class PlayerConditionDto
    {
        public string? Type { get; set; }
        public string? Element { get; set; }
        public int SkillId { get; set; }
        public int Value { get; set; }
        public int Level { get; set; }
    }

    sealed class LevelDto
    {
        public int Level { get; set; }
        public int MpConsume { get; set; }
        public int Power { get; set; }
        public int? AbnormalLevel { get; set; }
        public int MagicLevel { get; set; }
        public int MpInitialConsume { get; set; }
        public int ItemConsumeId { get; set; }
        public int ItemConsumeCount { get; set; }
        public int HpConsume { get; set; }
        public int? ReuseDelayMs { get; set; }
        public int? CoolTimeMs { get; set; }
        public int? HitTimeMs { get; set; }
        public List<ExtractableDto>? Extractable { get; set; }
        public double? AbsorbPart { get; set; }
        public int AbsorbAbs { get; set; }
    }

    sealed class ExtractableDto
    {
        public List<ExtractableItemDto>? Items { get; set; }
        public double Chance { get; set; }
    }

    sealed class ExtractableItemDto
    {
        public int Id { get; set; }
        public int Count { get; set; }
    }
}
