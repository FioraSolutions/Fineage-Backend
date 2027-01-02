using System.Collections.Frozen;
using System.Text.Json;

namespace Fineage.Game.Services;

/// <summary>aCis Interlude C6 <c>FeedableBeasts</c> growth / spice tables (#1734 PR6).</summary>
public sealed class FeedableBeastsCatalog
{
    public const string FileName = "feedable-beasts.json";

    static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    static FeedableBeastsCatalog? _cache;

    FeedableBeastsCatalog(
        int goldenSpiceSkillId,
        int crystalSpiceSkillId,
        int goldenSpiceItemId,
        int crystalSpiceItemId,
        FrozenSet<int> feedableBeastNpcIds,
        FrozenSet<int> tamedBeastNpcIds,
        FrozenDictionary<int, int> madCowPolymorph,
        IReadOnlyList<IReadOnlyList<string>> growthChatByStage,
        IReadOnlyList<string> tamedChatLines,
        FrozenDictionary<int, FeedableBeastGrowthDef> growthByNpcId)
    {
        GoldenSpiceSkillId = goldenSpiceSkillId;
        CrystalSpiceSkillId = crystalSpiceSkillId;
        GoldenSpiceItemId = goldenSpiceItemId;
        CrystalSpiceItemId = crystalSpiceItemId;
        FeedableBeastNpcIds = feedableBeastNpcIds;
        TamedBeastNpcIds = tamedBeastNpcIds;
        MadCowPolymorph = madCowPolymorph;
        GrowthChatByStage = growthChatByStage;
        TamedChatLines = tamedChatLines;
        GrowthByNpcId = growthByNpcId;
    }

    public int GoldenSpiceSkillId { get; }
    public int CrystalSpiceSkillId { get; }
    public int GoldenSpiceItemId { get; }
    public int CrystalSpiceItemId { get; }
    public FrozenSet<int> FeedableBeastNpcIds { get; }
    public FrozenSet<int> TamedBeastNpcIds { get; }
    public FrozenDictionary<int, int> MadCowPolymorph { get; }
    public IReadOnlyList<IReadOnlyList<string>> GrowthChatByStage { get; }
    public IReadOnlyList<string> TamedChatLines { get; }
    public FrozenDictionary<int, FeedableBeastGrowthDef> GrowthByNpcId { get; }

    public bool IsSpiceSkill(int skillId) =>
        skillId == GoldenSpiceSkillId || skillId == CrystalSpiceSkillId;

    public bool IsFeedableBeast(int npcId) => FeedableBeastNpcIds.Contains(npcId);

    public bool IsTamedBeast(int npcId) => TamedBeastNpcIds.Contains(npcId);

    public int SpiceItemIdForSkill(int skillId) => skillId switch
    {
        var id when id == GoldenSpiceSkillId => GoldenSpiceItemId,
        var id when id == CrystalSpiceSkillId => CrystalSpiceItemId,
        _ => 0
    };

    public bool TryGetGrowth(int npcId, out FeedableBeastGrowthDef def) => GrowthByNpcId.TryGetValue(npcId, out def!);

    public bool TryGrowthChatLine(int growthLevel, Random rng, out string line)
    {
        line = "";
        if (growthLevel < 0 || growthLevel >= GrowthChatByStage.Count)
            return false;
        var group = GrowthChatByStage[growthLevel];
        if (group.Count == 0)
            return false;
        line = group[rng.Next(group.Count)];
        return true;
    }

    public bool TryTamedChatLine(Random rng, out string line)
    {
        line = "";
        if (TamedChatLines.Count == 0)
            return false;
        line = TamedChatLines[rng.Next(TamedChatLines.Count)];
        return true;
    }

    public static FeedableBeastsCatalog LoadDefault()
    {
        if (_cache is { } cached)
            return cached;
        var path = TeleportCatalog.FindFile(FileName) ?? throw new FileNotFoundException($"Could not find data/{FileName}.");
        _cache = Parse(File.ReadAllText(path), path);
        return _cache;
    }

    public static FeedableBeastsCatalog Parse(string json, string source)
    {
        var file = JsonSerializer.Deserialize<FeedableBeastsFile>(json, JsonOptions)
                   ?? throw new InvalidDataException($"{source} was empty.");

        int goldenSkill = file.GoldenSpiceSkillId is > 0 ? file.GoldenSpiceSkillId.Value : 2188;
        int crystalSkill = file.CrystalSpiceSkillId is > 0 ? file.CrystalSpiceSkillId.Value : 2189;
        int goldenItem = file.GoldenSpiceItemId is > 0 ? file.GoldenSpiceItemId.Value : 6643;
        int crystalItem = file.CrystalSpiceItemId is > 0 ? file.CrystalSpiceItemId.Value : 6644;

        var feedable = new HashSet<int>();
        if (file.FeedableBeastNpcIds != null)
            AddIds(source, "feedableBeastNpcIds", file.FeedableBeastNpcIds, feedable);

        var tamed = new HashSet<int>();
        if (file.TamedBeastNpcIds != null)
            AddIds(source, "tamedBeastNpcIds", file.TamedBeastNpcIds, tamed);

        var madCow = new Dictionary<int, int>();
        if (file.MadCowPolymorph != null)
        {
            foreach (var pair in file.MadCowPolymorph)
            {
                if (pair.FromNpcId <= 0 || pair.ToNpcId <= 0)
                    throw new InvalidDataException($"{source} madCowPolymorph has non-positive npc id.");
                if (!madCow.TryAdd(pair.FromNpcId, pair.ToNpcId))
                    throw new InvalidDataException($"{source} madCowPolymorph lists fromNpcId {pair.FromNpcId} twice.");
            }
        }

        var chatGroups = ParseChatGroups(source, file.GrowthChatByStage);
        var tamedChat = ParseChatLines(source, "tamedChatLines", file.TamedChatLines);

        var growth = new Dictionary<int, FeedableBeastGrowthDef>();
        if (file.GrowthRows == null)
            throw new InvalidDataException($"{source} needs growthRows.");
        foreach (var row in file.GrowthRows)
        {
            if (row.NpcId <= 0)
                throw new InvalidDataException($"{source} growthRows has non-positive npcId.");
            if (row.GrowthLevel is not int level || level is < 0 or > 2)
                throw new InvalidDataException($"{source} npc {row.NpcId} needs growthLevel 0..2.");
            if (row.GrowthChancePercent is not int chance || chance is < 0 or > 100)
                throw new InvalidDataException($"{source} npc {row.NpcId} needs growthChancePercent 0..100.");

            FeedableBeastFoodDef? golden = null;
            FeedableBeastFoodDef? crystal = null;
            if (level < 2)
            {
                if (row.GoldenRandom is { Count: > 0 })
                    golden = FeedableBeastFoodDef.Random(row.GoldenRandom);
                if (row.CrystalRandom is { Count: > 0 })
                    crystal = FeedableBeastFoodDef.Random(row.CrystalRandom);
            }
            else
            {
                if (row.GoldenStage2 != null)
                    golden = ParseStage2(source, row.NpcId, "goldenStage2", row.GoldenStage2);
                if (row.CrystalStage2 != null)
                    crystal = ParseStage2(source, row.NpcId, "crystalStage2", row.CrystalStage2);
            }

            if (golden == null && crystal == null)
                throw new InvalidDataException($"{source} npc {row.NpcId} has no golden/crystal food table.");

            var def = new FeedableBeastGrowthDef(level, chance, golden, crystal);
            if (!growth.TryAdd(row.NpcId, def))
                throw new InvalidDataException($"{source} growthRows lists npcId {row.NpcId} twice.");
        }

        return new FeedableBeastsCatalog(
            goldenSkill,
            crystalSkill,
            goldenItem,
            crystalItem,
            feedable.ToFrozenSet(),
            tamed.ToFrozenSet(),
            madCow.ToFrozenDictionary(),
            chatGroups,
            tamedChat,
            growth.ToFrozenDictionary());
    }

    static FeedableBeastFoodDef ParseStage2(string source, int npcId, string field, FeedableBeastStage2Row row)
    {
        if (row.Wild is not { Count: 2 })
            throw new InvalidDataException($"{source} npc {npcId} {field}.wild needs exactly 2 npc ids.");
        if (row.TamedFighter <= 0 || row.TamedMage <= 0)
            throw new InvalidDataException($"{source} npc {npcId} {field} needs tamedFighter/tamedMage.");
        return FeedableBeastFoodDef.Stage2(row.Wild[0], row.Wild[1], row.TamedFighter, row.TamedMage);
    }

    static IReadOnlyList<IReadOnlyList<string>> ParseChatGroups(string source, List<List<string>>? groups)
    {
        if (groups == null || groups.Count == 0)
            return Array.Empty<IReadOnlyList<string>>();
        var result = new List<IReadOnlyList<string>>(groups.Count);
        foreach (var group in groups)
        {
            if (group is not { Count: > 0 })
                throw new InvalidDataException($"{source} has an empty growthChatByStage group.");
            var lines = new string[group.Count];
            for (int i = 0; i < lines.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(group[i]))
                    throw new InvalidDataException($"{source} has an empty growthChatByStage line.");
                lines[i] = group[i].Trim();
            }

            result.Add(lines);
        }

        return result;
    }

    static IReadOnlyList<string> ParseChatLines(string source, string name, List<string>? lines)
    {
        if (lines == null || lines.Count == 0)
            return Array.Empty<string>();
        var result = new string[lines.Count];
        for (int i = 0; i < result.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(lines[i]))
                throw new InvalidDataException($"{source} has an empty {name} entry.");
            result[i] = lines[i].Trim();
        }

        return result;
    }

    static void AddIds(string source, string field, IReadOnlyList<int> ids, HashSet<int> into)
    {
        foreach (int npcId in ids)
        {
            if (npcId <= 0)
                throw new InvalidDataException($"{source} {field} lists non-positive npcId {npcId}.");
            if (!into.Add(npcId))
                throw new InvalidDataException($"{source} {field} lists npcId {npcId} twice.");
        }
    }
}

/// <summary>Per-npc growth table (aCis <c>GrowthCapableMob</c>).</summary>
public sealed class FeedableBeastGrowthDef
{
    public FeedableBeastGrowthDef(int growthLevel, int growthChancePercent, FeedableBeastFoodDef? golden,
        FeedableBeastFoodDef? crystal)
    {
        GrowthLevel = growthLevel;
        GrowthChancePercent = growthChancePercent;
        Golden = golden;
        Crystal = crystal;
    }

    public int GrowthLevel { get; }
    public int GrowthChancePercent { get; }
    public FeedableBeastFoodDef? Golden { get; }
    public FeedableBeastFoodDef? Crystal { get; }

    public bool AcceptsSpice(int spiceItemId, FeedableBeastsCatalog catalog, out FeedableBeastFoodDef? food)
    {
        if (spiceItemId == catalog.GoldenSpiceItemId)
        {
            food = Golden;
            return food != null;
        }

        if (spiceItemId == catalog.CrystalSpiceItemId)
        {
            food = Crystal;
            return food != null;
        }

        food = null;
        return false;
    }
}

/// <summary>Food outcome table for one spice item id.</summary>
public sealed class FeedableBeastFoodDef
{
    FeedableBeastFoodDef(FeedableBeastFoodMode mode, int[]? randomNpcIds, int wildNormal, int wildMadCow,
        int tamedFighter, int tamedMage)
    {
        Mode = mode;
        RandomNpcIds = randomNpcIds;
        WildNormalNpcId = wildNormal;
        WildMadCowNpcId = wildMadCow;
        TamedFighterNpcId = tamedFighter;
        TamedMageNpcId = tamedMage;
    }

    public FeedableBeastFoodMode Mode { get; }
    public int[]? RandomNpcIds { get; }
    public int WildNormalNpcId { get; }
    public int WildMadCowNpcId { get; }
    public int TamedFighterNpcId { get; }
    public int TamedMageNpcId { get; }

    public static FeedableBeastFoodDef Random(IReadOnlyList<int> npcIds) =>
        new(FeedableBeastFoodMode.RandomPool, npcIds.ToArray(), 0, 0, 0, 0);

    public static FeedableBeastFoodDef Stage2(int wildNormal, int wildMadCow, int tamedFighter, int tamedMage) =>
        new(FeedableBeastFoodMode.Stage2Branch, null, wildNormal, wildMadCow, tamedFighter, tamedMage);

    public int PickNextNpcId(int growthLevel, bool feederIsMage, Random rng)
    {
        if (Mode == FeedableBeastFoodMode.RandomPool)
        {
            var pool = RandomNpcIds ?? throw new InvalidOperationException("feedable beast random pool is empty.");
            return pool[rng.Next(pool.Length)];
        }

        if (growthLevel != 2)
            throw new InvalidOperationException("stage2 food on non-stage-2 growth.");

        if (rng.Next(2) == 0)
            return feederIsMage ? TamedMageNpcId : TamedFighterNpcId;

        return rng.Next(5) == 0 ? WildMadCowNpcId : WildNormalNpcId;
    }
}

public enum FeedableBeastFoodMode
{
    RandomPool,
    Stage2Branch,
}

sealed class FeedableBeastsFile
{
    public int? GoldenSpiceSkillId { get; set; }
    public int? CrystalSpiceSkillId { get; set; }
    public int? GoldenSpiceItemId { get; set; }
    public int? CrystalSpiceItemId { get; set; }
    public List<int>? FeedableBeastNpcIds { get; set; }
    public List<int>? TamedBeastNpcIds { get; set; }
    public List<MadCowRow>? MadCowPolymorph { get; set; }
    public List<List<string>>? GrowthChatByStage { get; set; }
    public List<string>? TamedChatLines { get; set; }
    public List<FeedableBeastGrowthRow>? GrowthRows { get; set; }
}

sealed class MadCowRow
{
    public int FromNpcId { get; set; }
    public int ToNpcId { get; set; }
}

sealed class FeedableBeastGrowthRow
{
    public int NpcId { get; set; }
    public int? GrowthLevel { get; set; }
    public int? GrowthChancePercent { get; set; }
    public List<int>? GoldenRandom { get; set; }
    public List<int>? CrystalRandom { get; set; }
    public FeedableBeastStage2Row? GoldenStage2 { get; set; }
    public FeedableBeastStage2Row? CrystalStage2 { get; set; }
}

sealed class FeedableBeastStage2Row
{
    public List<int>? Wild { get; set; }
    public int TamedFighter { get; set; }
    public int TamedMage { get; set; }
}