using System.Text.Json;
using Fineage.Game.Skills;

namespace Fineage.Game.Services;

/// <summary>One level of a servitor summon skill (aCis SUMMON skill <c>expPenalty</c> + crystal costs).</summary>
public sealed record SummonLevel(
    int Level,
    int NpcId,
    int ItemId,
    int ItemCount,
    int UpkeepItemId,
    int UpkeepCount,
    int UpkeepIntervalSec,
    int LifeTimeSec,
    double ExpPenalty);

public sealed record SummonSkill(int SkillId, string Name, bool Corpse, IReadOnlyList<SummonLevel> Levels)
{
    public SummonLevel? At(int level) =>
        Levels.Count == 0 ? null : Levels[Math.Clamp(level, 1, Levels.Count) - 1];
}

/// <summary>Servitor summon skills (data/summons.json, transcribed from Mobius CT 0 stats/skills).</summary>
public sealed class SummonCatalog
{
    public const string FileName = "summons.json";
    /// <summary>Mobius Summon effect: upkeep every 240 s unless the skill sets its own interval (siege weapons 60 s).</summary>
    public const int DefaultUpkeepIntervalSec = 240;
    public const int SiegeUpkeepIntervalSec = 60;

    readonly Dictionary<int, SummonSkill> _bySkill;
    readonly Dictionary<int, IReadOnlyList<(int SkillId, int Level)>> _npcSkills;
    readonly SummonActionCatalog _actions;

    SummonCatalog(
        Dictionary<int, SummonSkill> bySkill,
        Dictionary<int, IReadOnlyList<(int SkillId, int Level)>> npcSkills,
        SummonActionCatalog? actions = null)
    {
        _bySkill = bySkill;
        _npcSkills = npcSkills;
        _actions = actions ?? SummonActionCatalog.Empty;
    }

    public static SummonCatalog Empty { get; } = new([], []);

    public SummonActionCatalog Actions => _actions;

    /// <summary>Find an NPC id whose parameters or PetSkillData can cast <paramref name="action"/>.</summary>
    public bool TryFindNpcForAction(SummonActionRow action, int summonLevel, out int npcId, bool servitorOnly) =>
        TryFindNpcForAction(action, out npcId, out _, servitorOnly, probeLevel: summonLevel);

    /// <summary>
    /// Pick an NPC and summon level that <see cref="SummonActionCatalog.TryResolve"/> accepts (matrix / tests must spawn at
    /// <paramref name="summonLevel"/>).
    /// </summary>
    public bool TryFindNpcForAction(
        SummonActionRow action,
        out int npcId,
        out int summonLevel,
        bool servitorOnly,
        int probeLevel = 0)
    {
        npcId = 0;
        summonLevel = 0;
        foreach (int id in ActionNpcCandidates(servitorOnly))
        {
            int level = probeLevel > 0
                ? probeLevel
                : id is 12311 or 12312
                    ? 20
                    : DefaultLevelForServitorNpc(id);
            if (level <= 0 || !Actions.TryResolve(id, action, level, out _, out _))
                continue;
            npcId = id;
            summonLevel = level;
            return true;
        }

        return false;
    }

    IEnumerable<int> ActionNpcCandidates(bool servitorOnly)
    {
        if (servitorOnly)
        {
            foreach (int id in _bySkill.Values.SelectMany(s => s.Levels).Select(l => l.NpcId).Distinct())
                yield return id;
            yield break;
        }

        var seen = new HashSet<int>();
        foreach (int id in _bySkill.Values.SelectMany(s => s.Levels).Select(l => l.NpcId).Distinct())
        {
            if (seen.Add(id))
                yield return id;
        }

        foreach (int id in Actions.KnownNpcIds())
        {
            if (seen.Add(id))
                yield return id;
        }
    }

    int DefaultLevelForServitorNpc(int npcId)
    {
        foreach (var skill in _bySkill.Values)
        {
            foreach (var level in skill.Levels)
            {
                if (level.NpcId == npcId)
                    return level.Level;
            }
        }

        return 40;
    }

    /// <summary>Attack skills the servitor can be ordered to use (Mobius NPC skillList, rollable by skill-combat.json).</summary>
    public IReadOnlyList<(int SkillId, int Level)> SkillsOf(int npcId) =>
        _npcSkills.TryGetValue(npcId, out var rows) ? rows : [];

    public SummonSkill? Find(int skillId) => _bySkill.TryGetValue(skillId, out var s) ? s : null;

    public bool IsSummonSkill(int skillId) => _bySkill.ContainsKey(skillId);

    public IReadOnlyCollection<SummonSkill> All => _bySkill.Values;

    sealed class FileDto
    {
        public List<SummonSkillDto>? Summons { get; set; }
        public Dictionary<string, List<int[]>>? NpcSkills { get; set; }
    }

    sealed class SummonSkillDto
    {
        public int SkillId { get; set; }
        public string Name { get; set; } = "";
        public bool Corpse { get; set; }
        public List<SummonLevelDto>? Levels { get; set; }
    }

    sealed class SummonLevelDto
    {
        public int Level { get; set; }
        public int NpcId { get; set; }
        public int ItemId { get; set; }
        public int ItemCount { get; set; }
        public int UpkeepItemId { get; set; }
        public int UpkeepCount { get; set; }
        public int UpkeepIntervalSec { get; set; }
        public int LifeTimeSec { get; set; }
        public double? ExpPenalty { get; set; }
        public double? ExpMultiplier { get; set; }

        public SummonLevel ToLevel()
        {
            double penalty = ExpPenalty ?? (ExpMultiplier.HasValue ? 1d - ExpMultiplier.Value : 0d);
            return new SummonLevel(Level, NpcId, ItemId, ItemCount, UpkeepItemId, UpkeepCount, UpkeepIntervalSec,
                LifeTimeSec, penalty);
        }
    }

    public static SummonCatalog LoadDefault()
    {
        var path = TeleportCatalog.FindFile(FileName) ?? throw new FileNotFoundException($"Could not find data/{FileName}.");
        var parsed = Parse(File.ReadAllText(path), path);
        var actionsPath = TeleportCatalog.FindFile(SummonActionCatalog.FileName)
            ?? throw new FileNotFoundException($"Could not find data/{SummonActionCatalog.FileName}.");
        var actions = SummonActionCatalog.Parse(File.ReadAllText(actionsPath), actionsPath);
        var skillsPath = TeleportCatalog.FindFile(SkillCatalog.FileName)
            ?? throw new FileNotFoundException($"Could not find data/{SkillCatalog.FileName}.");
        var skills = SkillCatalog.Load(skillsPath);
        actions.ValidateAgainst(parsed, skills);
        return new SummonCatalog(parsed._bySkill, parsed._npcSkills, actions);
    }

    public static SummonCatalog Parse(string json, string source = FileName)
    {
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var file = JsonSerializer.Deserialize<FileDto>(json, options) ?? throw new InvalidDataException($"{source} was empty.");
        var map = new Dictionary<int, SummonSkill>();
        foreach (var skill in file.Summons ?? [])
        {
            if (skill.SkillId <= 0 || skill.Levels is not { Count: > 0 })
                throw new InvalidDataException($"{source} has a summon skill without id or levels.");
            var levels = skill.Levels.Select(static l => l.ToLevel()).ToList();
            foreach (var level in levels)
            {
                if (level.NpcId <= 0 || level.LifeTimeSec <= 0 || level.ExpPenalty is < 0 or > 1 || level.ItemCount < 0 ||
                    level.UpkeepCount < 0)
                    throw new InvalidDataException($"{source} skill {skill.SkillId} level {level.Level} is invalid.");
            }

            var converted = new SummonSkill(skill.SkillId, skill.Name, skill.Corpse, levels);
            if (!map.TryAdd(skill.SkillId, converted))
                throw new InvalidDataException($"{source} repeats skill {skill.SkillId}.");
        }

        var skills = new Dictionary<int, IReadOnlyList<(int SkillId, int Level)>>();
        foreach (var (key, rows) in file.NpcSkills ?? [])
        {
            if (!int.TryParse(key, out int npcId) || rows.Any(static r => r.Length != 2 || r[0] <= 0 || r[1] <= 0))
                throw new InvalidDataException($"{source} npcSkills row {key} is invalid.");
            skills[npcId] = rows.Select(static r => (r[0], r[1])).ToArray();
        }

        return new SummonCatalog(map, skills);
    }
}

/// <summary>Mobius RequestActionUse specials: action bindings, NPC parameter skills, PetSkillData levels.</summary>
public sealed class SummonActionCatalog
{
    public const string FileName = "summon-actions.json";

    readonly Dictionary<int, SummonActionRow> _actions;
    readonly Dictionary<int, Dictionary<string, (int SkillId, int Level)>> _npcParams;
    readonly Dictionary<int, IReadOnlyList<(int SkillId, int Level)>> _petSkills;

    SummonActionCatalog(
        Dictionary<int, SummonActionRow> actions,
        Dictionary<int, Dictionary<string, (int SkillId, int Level)>> npcParams,
        Dictionary<int, IReadOnlyList<(int SkillId, int Level)>> petSkills,
        IReadOnlyList<int> noNpcParameterActionIds)
    {
        _actions = actions;
        _npcParams = npcParams;
        _petSkills = petSkills;
        NoNpcParameterActionIds = noNpcParameterActionIds;
    }

    public static SummonActionCatalog Empty { get; } = new([], [], [], []);

    public IReadOnlyList<int> NoNpcParameterActionIds { get; }

    public IReadOnlyCollection<SummonActionRow> All => _actions.Values;

    public IEnumerable<int> KnownNpcIds() =>
        _npcParams.Keys.Concat(_petSkills.Keys).Distinct();

    public SummonActionRow? Find(int actionId) => _actions.TryGetValue(actionId, out var row) ? row : null;

    public bool TryFindSupportingNpc(SummonActionRow action, int summonLevel, out int npcId)
    {
        npcId = 0;
        foreach (var (id, _) in _npcParams)
        {
            if (TryResolve(id, action, summonLevel, out _, out _))
            {
                npcId = id;
                return true;
            }
        }

        foreach (var (id, _) in _petSkills)
        {
            if (TryResolve(id, action, summonLevel, out _, out _))
            {
                npcId = id;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Resolve the skill a summon casts for a special action. Named actions read the NPC parameter;
    /// hardcoded skill ids read PetSkillData (skillLevel 0 scales with pet level like Mobius).
    /// </summary>
    public bool TryResolve(int npcId, SummonActionRow action, int summonLevel, out int skillId, out int level)
    {
        skillId = 0;
        level = 0;
        if (action.Kind != "skill")
            return false;
        if (!string.IsNullOrEmpty(action.SkillName))
        {
            if (!_npcParams.TryGetValue(npcId, out var names) ||
                !names.TryGetValue(action.SkillName, out var row) ||
                row.SkillId <= 0 || row.Level <= 0)
                return false;
            skillId = row.SkillId;
            level = row.Level;
            return true;
        }

        if (action.SkillId <= 0)
            return false;
        skillId = action.SkillId;
        if (_petSkills.TryGetValue(npcId, out var tree))
        {
            int best = 0;
            foreach (var (id, skillLevel) in tree)
            {
                if (id != skillId)
                    continue;
                if (skillLevel == 0)
                    best = Math.Max(best, ScaledPetSkillLevel(summonLevel));
                else if (skillLevel > best)
                    best = skillLevel;
            }
            if (best <= 0)
                return false;
            level = best;
            return true;
        }

        return false;
    }

    /// <summary>Mobius <c>PetSkillData.getAvailableLevel</c> when skillLevel is 0.</summary>
    public static int ScaledPetSkillLevel(int petLevel)
    {
        int level = petLevel < 70 ? Math.Max(1, petLevel / 10) : 7 + (petLevel - 70) / 5;
        return Math.Max(1, level);
    }

    public void ValidateAgainst(SummonCatalog summons, SkillCatalog skills)
    {
        ArgumentNullException.ThrowIfNull(skills);
        if (_actions.Count == 0)
            throw new InvalidDataException($"{FileName} has no actions.");
        int[] expected =
        [
            32, 36, 39, 41, 42, 43, 44, 45, 46, 47, 48, 1000,
            1003, 1004, 1005, 1006, 1007, 1008, 1009, 1010, 1011, 1012, 1013, 1014, 1015, 1016, 1017,
            1031, 1032, 1033, 1034, 1035, 1036, 1037, 1038, 1039, 1040
        ];
        foreach (int id in expected)
        {
            if (!_actions.ContainsKey(id))
                throw new InvalidDataException($"{FileName} is missing special action {id}.");
        }
        foreach (var action in _actions.Values)
        {
            if (action.Kind is not "skill")
                throw new InvalidDataException($"{FileName} action {action.ActionId} has unknown kind {action.Kind}.");
            if (action.Kind == "skill" && string.IsNullOrEmpty(action.SkillName) && action.SkillId <= 0)
                throw new InvalidDataException($"{FileName} action {action.ActionId} has neither skillName nor skillId.");
            if (action.Kind == "skill" && !string.IsNullOrEmpty(action.SkillName) && action.SkillId > 0)
                throw new InvalidDataException($"{FileName} action {action.ActionId} sets both skillName and skillId.");
        }

        foreach (int id in NoNpcParameterActionIds)
        {
            if (!_actions.TryGetValue(id, out var row))
                throw new InvalidDataException($"{FileName} lists no-parameter action {id} that is not in actions.");
            if (!string.IsNullOrEmpty(row.SkillName))
                throw new InvalidDataException($"{FileName} action {id} is listed as no-NPC-parameter but has skillName {row.SkillName}.");
        }

        foreach (var (npcId, names) in _npcParams)
        {
            if (npcId <= 0)
                throw new InvalidDataException($"{FileName} npcParams has a non-positive npc id.");
            foreach (var (name, skill) in names)
            {
                if (string.IsNullOrWhiteSpace(name) || skill.SkillId <= 0 || skill.Level <= 0)
                    throw new InvalidDataException($"{FileName} npc {npcId} parameter {name} is invalid.");
            }
        }

        foreach (var skill in summons.All)
        {
            foreach (var level in skill.Levels)
            {
                if (level.NpcId <= 0)
                    throw new InvalidDataException($"{FileName} summon skill {skill.SkillId} has an invalid npc.");
            }
        }

        foreach (var (npcId, names) in _npcParams)
        {
            foreach (var (_, pair) in names)
                ValidateSkillLevel(skills, pair.SkillId, pair.Level, $"npc {npcId}");
        }

        foreach (var (npcId, rows) in _petSkills)
        {
            foreach (var (skillId, skillLevel) in rows)
            {
                if (skillLevel == 0)
                    continue;
                ValidateSkillLevel(skills, skillId, skillLevel, $"pet {npcId}");
            }
        }

        foreach (var action in _actions.Values)
        {
            if (action.SkillId <= 0)
                continue;
            foreach (var (npcId, rows) in _petSkills)
            {
                foreach (var (skillId, skillLevel) in rows)
                {
                    if (skillId != action.SkillId || skillLevel == 0)
                        continue;
                    ValidateSkillLevel(skills, skillId, skillLevel, $"action {action.ActionId} pet {npcId}");
                }
            }
        }
    }

    static void ValidateSkillLevel(SkillCatalog skills, int skillId, int level, string context)
    {
        var template = skills.Find(skillId)
            ?? throw new InvalidDataException($"{FileName} {context} references missing skill {skillId}.");
        if (!template.TryLevelData(level, out _))
            throw new InvalidDataException($"{FileName} {context} references skill {skillId} level {level} which is not defined.");
    }

    public static SummonActionCatalog Parse(string json, string source = FileName)
    {
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var file = JsonSerializer.Deserialize<ActionFileDto>(json, options)
            ?? throw new InvalidDataException($"{source} was empty.");
        var actions = new Dictionary<int, SummonActionRow>();
        foreach (var row in file.Actions ?? [])
        {
            if (row.ActionId <= 0 || string.IsNullOrWhiteSpace(row.Kind) || string.IsNullOrWhiteSpace(row.Owner))
                throw new InvalidDataException($"{source} has an action without id, kind or owner.");
            if (!actions.TryAdd(row.ActionId, row))
                throw new InvalidDataException($"{source} repeats action {row.ActionId}.");
        }

        var npcParams = new Dictionary<int, Dictionary<string, (int SkillId, int Level)>>();
        foreach (var (key, names) in file.NpcParams ?? [])
        {
            if (!int.TryParse(key, out int npcId) || names == null)
                throw new InvalidDataException($"{source} npcParams row {key} is invalid.");
            var map = new Dictionary<string, (int, int)>(StringComparer.Ordinal);
            foreach (var (name, pair) in names)
            {
                if (pair is not { Length: 2 } || pair[0] <= 0 || pair[1] <= 0)
                    throw new InvalidDataException($"{source} npc {npcId} parameter {name} is invalid.");
                map[name] = (pair[0], pair[1]);
            }
            npcParams[npcId] = map;
        }

        var petSkills = new Dictionary<int, IReadOnlyList<(int SkillId, int Level)>>();
        foreach (var (key, rows) in file.PetSkills ?? [])
        {
            if (!int.TryParse(key, out int npcId) || rows.Any(static r => r.Length != 2 || r[0] <= 0 || r[1] < 0))
                throw new InvalidDataException($"{source} petSkills row {key} is invalid.");
            petSkills[npcId] = rows.Select(static r => (r[0], r[1])).ToArray();
        }

        return new SummonActionCatalog(actions, npcParams, petSkills, file.NoNpcParameterActionIds ?? []);
    }

    sealed class ActionFileDto
    {
        public List<SummonActionRow>? Actions { get; set; }
        public Dictionary<string, Dictionary<string, int[]>>? NpcParams { get; set; }
        public Dictionary<string, List<int[]>>? PetSkills { get; set; }
        public List<int>? NoNpcParameterActionIds { get; set; }
    }
}

public sealed class SummonActionRow
{
    public int ActionId { get; set; }
    public string Owner { get; set; } = "";
    public string Kind { get; set; } = "";
    public string? SkillName { get; set; }
    public int SkillId { get; set; }
    public string? Target { get; set; }
}
