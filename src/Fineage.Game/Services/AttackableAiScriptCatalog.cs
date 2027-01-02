using System.Collections.Frozen;
using System.Text.Json;

namespace Fineage.Game.Services;

/// <summary>
/// aCis <c>L2AttackableAIScript</c> group templates (MoS, SeeThroughSilentMove, …) keyed by script id and npc id (#1734).
/// </summary>
public sealed class AttackableAiScriptCatalog
{
    public const string FileName = "attackable-ai-scripts.json";

    static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    static AttackableAiScriptCatalog? _cache;

    AttackableAiScriptCatalog(
        FrozenSet<int> seeThroughSilentMoveNpcIds,
        FrozenSet<int> monasteryWeaponGateNpcIds,
        FrozenSet<int> monasteryAggDamageReactionNpcIds,
        FrozenSet<int> fleeingVictimNpcIds,
        FrozenSet<int> fleeingElpyNpcIds,
        int fleeVictimMaxOffset,
        int fleeElpyMaxOffset,
        FrozenSet<int> olMahumGeneralNpcIds,
        string olMahumFirstAttackShout,
        IReadOnlyList<string> olMahumLowHpShouts,
        double olMahumLowHpRatio,
        int olMahumLowHpShoutChancePercent,
        FrozenDictionary<int, SummonMinionWaveDef> summonMinionWaves,
        IReadOnlyList<IReadOnlyList<string>> polymorphOnAttackChatGroups,
        FrozenDictionary<int, PolymorphOnAttackDef> polymorphOnAttack,
        FrozenDictionary<int, int> polymorphAngel,
        FrozenDictionary<int, SplendorTransformDef> splendorTransforms,
        FrozenSet<int> chestNpcIds,
        int chestIsBoxChancePercent,
        int chestBoxKeySkillId,
        int chestDeluxeKeySkillId,
        int chestSelfDestructSkillId,
        int chestKeyLevelDecreasePercent,
        int chestBoxKeyBaseChancePercent,
        int chestDeluxeKeyBaseChancePercent,
        FrozenSet<int> hotSpringsNpcIds,
        FrozenDictionary<int, int> hotSpringsDiseaseByNpcId,
        int hotSpringsMalariaSkillId,
        int hotSpringsDiseaseChancePercent)
    {
        SeeThroughSilentMoveNpcIds = seeThroughSilentMoveNpcIds;
        MonasteryWeaponGateNpcIds = monasteryWeaponGateNpcIds;
        MonasteryAggDamageReactionNpcIds = monasteryAggDamageReactionNpcIds;
        FleeingVictimNpcIds = fleeingVictimNpcIds;
        FleeingElpyNpcIds = fleeingElpyNpcIds;
        FleeVictimMaxOffset = fleeVictimMaxOffset;
        FleeElpyMaxOffset = fleeElpyMaxOffset;
        OlMahumGeneralNpcIds = olMahumGeneralNpcIds;
        OlMahumFirstAttackShout = olMahumFirstAttackShout;
        OlMahumLowHpShouts = olMahumLowHpShouts;
        OlMahumLowHpRatio = olMahumLowHpRatio;
        OlMahumLowHpShoutChancePercent = olMahumLowHpShoutChancePercent;
        SummonMinionWaves = summonMinionWaves;
        PolymorphOnAttackChatGroups = polymorphOnAttackChatGroups;
        PolymorphOnAttack = polymorphOnAttack;
        PolymorphAngel = polymorphAngel;
        SplendorTransforms = splendorTransforms;
        ChestNpcIds = chestNpcIds;
        ChestIsBoxChancePercent = chestIsBoxChancePercent;
        ChestBoxKeySkillId = chestBoxKeySkillId;
        ChestDeluxeKeySkillId = chestDeluxeKeySkillId;
        ChestSelfDestructSkillId = chestSelfDestructSkillId;
        ChestKeyLevelDecreasePercent = chestKeyLevelDecreasePercent;
        ChestBoxKeyBaseChancePercent = chestBoxKeyBaseChancePercent;
        ChestDeluxeKeyBaseChancePercent = chestDeluxeKeyBaseChancePercent;
        HotSpringsNpcIds = hotSpringsNpcIds;
        HotSpringsDiseaseByNpcId = hotSpringsDiseaseByNpcId;
        HotSpringsMalariaSkillId = hotSpringsMalariaSkillId;
        HotSpringsDiseaseChancePercent = hotSpringsDiseaseChancePercent;
    }

    public FrozenSet<int> SeeThroughSilentMoveNpcIds { get; }
    public FrozenSet<int> MonasteryWeaponGateNpcIds { get; }
    public FrozenSet<int> MonasteryAggDamageReactionNpcIds { get; }
    public FrozenSet<int> FleeingVictimNpcIds { get; }
    public FrozenSet<int> FleeingElpyNpcIds { get; }
    public int FleeVictimMaxOffset { get; }
    public int FleeElpyMaxOffset { get; }
    public FrozenSet<int> OlMahumGeneralNpcIds { get; }
    public string OlMahumFirstAttackShout { get; }
    public IReadOnlyList<string> OlMahumLowHpShouts { get; }
    public double OlMahumLowHpRatio { get; }
    public int OlMahumLowHpShoutChancePercent { get; }
    public FrozenDictionary<int, SummonMinionWaveDef> SummonMinionWaves { get; }
    public IReadOnlyList<IReadOnlyList<string>> PolymorphOnAttackChatGroups { get; }
    public FrozenDictionary<int, PolymorphOnAttackDef> PolymorphOnAttack { get; }
    public FrozenDictionary<int, int> PolymorphAngel { get; }
    public FrozenDictionary<int, SplendorTransformDef> SplendorTransforms { get; }
    public FrozenSet<int> ChestNpcIds { get; }
    public int ChestIsBoxChancePercent { get; }
    public int ChestBoxKeySkillId { get; }
    public int ChestDeluxeKeySkillId { get; }
    public int ChestSelfDestructSkillId { get; }
    public int ChestKeyLevelDecreasePercent { get; }
    public int ChestBoxKeyBaseChancePercent { get; }
    public int ChestDeluxeKeyBaseChancePercent { get; }
    public FrozenSet<int> HotSpringsNpcIds { get; }
    public FrozenDictionary<int, int> HotSpringsDiseaseByNpcId { get; }
    public int HotSpringsMalariaSkillId { get; }
    public int HotSpringsDiseaseChancePercent { get; }

    public bool SeeThroughSilentMove(int npcId) => SeeThroughSilentMoveNpcIds.Contains(npcId);
    public bool MonasteryWeaponGate(int npcId) => MonasteryWeaponGateNpcIds.Contains(npcId);
    public bool MonasteryAggDamageReaction(int npcId) => MonasteryAggDamageReactionNpcIds.Contains(npcId);
    public bool FleeingVictim(int npcId) => FleeingVictimNpcIds.Contains(npcId);
    public bool FleeingElpy(int npcId) => FleeingElpyNpcIds.Contains(npcId);
    public bool OlMahumGeneral(int npcId) => OlMahumGeneralNpcIds.Contains(npcId);
    public bool TrySummonMinionWave(int leaderNpcId, out SummonMinionWaveDef wave)
    {
        if (SummonMinionWaves.TryGetValue(leaderNpcId, out var found))
        {
            wave = found;
            return true;
        }

        wave = null!;
        return false;
    }

    public bool TryPolymorphOnAttack(int npcId, out PolymorphOnAttackDef def) => PolymorphOnAttack.TryGetValue(npcId, out def!);

    public bool TryPolymorphAngel(int npcId, out int angelNpcId) => PolymorphAngel.TryGetValue(npcId, out angelNpcId);

    public bool TrySplendorTransform(int npcId, out SplendorTransformDef def) => SplendorTransforms.TryGetValue(npcId, out def!);

    public bool TryPolymorphOnAttackChatLine(int groupIndex, Random rng, out string line)
    {
        line = "";
        if (groupIndex < 0 || groupIndex >= PolymorphOnAttackChatGroups.Count)
            return false;
        var group = PolymorphOnAttackChatGroups[groupIndex];
        if (group.Count == 0)
            return false;
        line = group[rng.Next(group.Count)];
        return true;
    }

    public bool Chest(int npcId) => ChestNpcIds.Contains(npcId);

    public bool HotSprings(int npcId) => HotSpringsNpcIds.Contains(npcId);

    public bool TryHotSpringsDisease(int npcId, out int diseaseSkillId) =>
        HotSpringsDiseaseByNpcId.TryGetValue(npcId, out diseaseSkillId);

    /// <summary>aCis <c>Chests</c> deluxe/box key open chance in percent (may be ≤ 0).</summary>
    public int ChestKeyOpenChancePercent(int skillId, int skillLevel, int chestLevel)
    {
        if (skillId != ChestBoxKeySkillId && skillId != ChestDeluxeKeySkillId)
            return 100;
        int gradesOff = Math.Abs((chestLevel / 10) - Math.Max(1, skillLevel));
        int baseline = skillId == ChestBoxKeySkillId ? ChestBoxKeyBaseChancePercent : ChestDeluxeKeyBaseChancePercent;
        return baseline - gradesOff * ChestKeyLevelDecreasePercent;
    }


    public static AttackableAiScriptCatalog LoadDefault()
    {
        if (_cache is { } cached)
            return cached;
        var path = TeleportCatalog.FindFile(FileName) ?? throw new FileNotFoundException($"Could not find data/{FileName}.");
        _cache = Parse(File.ReadAllText(path), path);
        return _cache;
    }

    public static AttackableAiScriptCatalog Parse(string json, string source)
    {
        var file = JsonSerializer.Deserialize<AttackableAiScriptFile>(json, JsonOptions)
                   ?? throw new InvalidDataException($"{source} was empty.");
        if (file.Scripts == null)
            throw new InvalidDataException($"{source} needs a scripts array.");

        var seeThrough = new HashSet<int>();
        var monasteryGate = new HashSet<int>();
        var monasteryAgg = new HashSet<int>();
        var fleeVictim = new HashSet<int>();
        var fleeElpy = new HashSet<int>();
        int fleeVictimOffset = 40;
        int fleeElpyOffset = 200;
        var olMahumIds = new HashSet<int>();
        string olMahumFirst = "I will definitely repay this humiliation!";
        var olMahumLow = new List<string>();
        double olMahumLowRatio = 0.5;
        int olMahumLowChance = 50;
        var summonWaves = new Dictionary<int, SummonMinionWaveDef>();
        var polymorphChatGroups = new List<IReadOnlyList<string>>();
        var polymorphOnAttack = new Dictionary<int, PolymorphOnAttackDef>();
        var polymorphAngel = new Dictionary<int, int>();
        var splendorTransforms = new Dictionary<int, SplendorTransformDef>();
        var chestIds = new HashSet<int>();
        int chestIsBoxChance = 40;
        int chestBoxKeySkill = 2065;
        int chestDeluxeKeySkill = 2229;
        int chestSelfDestructSkill = 4143;
        int chestKeyLevelDecrease = 40;
        int chestBoxKeyBase = 60;
        int chestDeluxeKeyBase = 100;
        var hotSpringsIds = new HashSet<int>();
        var hotSpringsDisease = new Dictionary<int, int>();
        int hotSpringsMalaria = 4554;
        int hotSpringsDiseaseChance = 1;

        foreach (var row in file.Scripts)
        {
            if (string.IsNullOrWhiteSpace(row.Id))
                throw new InvalidDataException($"{source} has a script row with no id.");
            string id = row.Id.Trim();
            if (!string.Equals(row.Status, "implemented", StringComparison.OrdinalIgnoreCase))
                continue;

            if (id.Equals("SeeThroughSilentMove", StringComparison.OrdinalIgnoreCase))
                AddNpcIds(source, id, row.NpcIds, seeThrough);
            else if (id.Equals("Monastery", StringComparison.OrdinalIgnoreCase))
            {
                AddNpcIds(source, id, row.MonasteryWeaponGateNpcIds, monasteryGate);
                AddNpcIds(source, id, row.MonasteryAggDamageReactionNpcIds, monasteryAgg);
            }
            else if (id.Equals("FleeingNpc", StringComparison.OrdinalIgnoreCase))
            {
                AddNpcIds(source, id, row.FleeingVictimNpcIds, fleeVictim);
                AddNpcIds(source, id, row.FleeingElpyNpcIds, fleeElpy);
                if (row.FleeVictimMaxOffset is > 0)
                    fleeVictimOffset = row.FleeVictimMaxOffset.Value;
                if (row.FleeElpyMaxOffset is > 0)
                    fleeElpyOffset = row.FleeElpyMaxOffset.Value;
            }
            else if (id.Equals("OlMahumGeneral", StringComparison.OrdinalIgnoreCase))
            {
                AddNpcIds(source, id, row.NpcIds, olMahumIds);
                if (!string.IsNullOrWhiteSpace(row.OlMahumFirstAttackShout))
                    olMahumFirst = row.OlMahumFirstAttackShout.Trim();
                if (row.OlMahumLowHpShouts != null)
                {
                    foreach (string line in row.OlMahumLowHpShouts)
                    {
                        if (string.IsNullOrWhiteSpace(line))
                            throw new InvalidDataException($"{source} script '{id}' has an empty olMahumLowHpShouts entry.");
                        olMahumLow.Add(line.Trim());
                    }
                }

                if (row.OlMahumLowHpRatio is > 0 and <= 1)
                    olMahumLowRatio = row.OlMahumLowHpRatio.Value;
                if (row.OlMahumLowHpShoutChancePercent is >= 0 and <= 100)
                    olMahumLowChance = row.OlMahumLowHpShoutChancePercent.Value;
            }
            else if (id.Equals("SummonMinions", StringComparison.OrdinalIgnoreCase))
            {
                if (row.SummonMinionWaves == null)
                    throw new InvalidDataException($"{source} script '{id}' needs summonMinionWaves.");
                foreach (var waveRow in row.SummonMinionWaves)
                {
                    if (waveRow.LeaderNpcId <= 0)
                        throw new InvalidDataException($"{source} script '{id}' has a non-positive leaderNpcId.");
                    if (waveRow.MinionNpcIds is not { Count: > 0 })
                        throw new InvalidDataException($"{source} script '{id}' leader {waveRow.LeaderNpcId} needs minionNpcIds.");
                    var minions = new int[waveRow.MinionNpcIds.Count];
                    for (int i = 0; i < minions.Length; i++)
                    {
                        int mid = waveRow.MinionNpcIds[i];
                        if (mid <= 0)
                            throw new InvalidDataException($"{source} script '{id}' leader {waveRow.LeaderNpcId} lists non-positive minion {mid}.");
                        minions[i] = mid;
                    }

                    IReadOnlyList<string>? shouts = null;
                    if (waveRow.LeaderShoutLines is { Count: > 0 })
                    {
                        var lines = new string[waveRow.LeaderShoutLines.Count];
                        for (int i = 0; i < lines.Length; i++)
                        {
                            if (string.IsNullOrWhiteSpace(waveRow.LeaderShoutLines[i]))
                                throw new InvalidDataException($"{source} script '{id}' leader {waveRow.LeaderNpcId} has an empty leaderShoutLines entry.");
                            lines[i] = waveRow.LeaderShoutLines[i].Trim();
                        }

                        shouts = lines;
                    }

                    bool hate = waveRow.MinionsHateAttacker ?? true;
                    if (!summonWaves.TryAdd(waveRow.LeaderNpcId, new SummonMinionWaveDef(minions, shouts, hate)))
                        throw new InvalidDataException($"{source} script '{id}' lists leaderNpcId {waveRow.LeaderNpcId} twice.");
                }
            }
            else if (id.Equals("PolymorphingOnAttack", StringComparison.OrdinalIgnoreCase))
            {
                if (row.PolymorphOnAttackChatGroups != null)
                {
                    foreach (var group in row.PolymorphOnAttackChatGroups)
                    {
                        if (group is not { Count: > 0 })
                            throw new InvalidDataException($"{source} script '{id}' has an empty polymorphOnAttackChatGroups entry.");
                        var lines = new string[group.Count];
                        for (int i = 0; i < lines.Length; i++)
                        {
                            if (string.IsNullOrWhiteSpace(group[i]))
                                throw new InvalidDataException($"{source} script '{id}' has an empty polymorph chat line.");
                            lines[i] = group[i].Trim();
                        }

                        polymorphChatGroups.Add(lines);
                    }
                }

                if (row.PolymorphOnAttackRows == null)
                    throw new InvalidDataException($"{source} script '{id}' needs polymorphOnAttackRows.");
                foreach (var morph in row.PolymorphOnAttackRows)
                {
                    if (morph.NpcId <= 0 || morph.NextNpcId <= 0)
                        throw new InvalidDataException($"{source} script '{id}' has a non-positive npc id in polymorphOnAttackRows.");
                    if (morph.HpThresholdPercent is not { } hpThreshold || hpThreshold is <= 0 or > 100)
                        throw new InvalidDataException($"{source} script '{id}' npc {morph.NpcId} needs hpThresholdPercent in 1..100.");
                    if (morph.ChancePercent is not { } chance || chance is < 0 or > 100)
                        throw new InvalidDataException($"{source} script '{id}' npc {morph.NpcId} needs chancePercent in 0..100.");
                    int chatIdx = morph.ChatLineGroupIndex ?? -1;
                    if (!polymorphOnAttack.TryAdd(morph.NpcId,
                            new PolymorphOnAttackDef(morph.NextNpcId, hpThreshold, chance, chatIdx)))
                        throw new InvalidDataException($"{source} script '{id}' lists npcId {morph.NpcId} twice.");
                }
            }
            else if (id.Equals("PolymorphingAngel", StringComparison.OrdinalIgnoreCase))
            {
                if (row.PolymorphAngelPairs == null)
                    throw new InvalidDataException($"{source} script '{id}' needs polymorphAngelPairs.");
                foreach (var pair in row.PolymorphAngelPairs)
                {
                    if (pair.NpcId <= 0 || pair.AngelNpcId <= 0)
                        throw new InvalidDataException($"{source} script '{id}' has a non-positive polymorphAngelPairs entry.");
                    if (!polymorphAngel.TryAdd(pair.NpcId, pair.AngelNpcId))
                        throw new InvalidDataException($"{source} script '{id}' lists npcId {pair.NpcId} twice.");
                }
            }
            else if (id.Equals("Splendor", StringComparison.OrdinalIgnoreCase))
            {
                if (row.SplendorTransforms == null)
                    throw new InvalidDataException($"{source} script '{id}' needs splendorTransforms.");
                foreach (var spl in row.SplendorTransforms)
                {
                    if (spl.NpcId <= 0 || spl.NextNpcId <= 0)
                        throw new InvalidDataException($"{source} script '{id}' has a non-positive splendorTransforms entry.");
                    if (spl.ChancePercent is not { } splChance || splChance is < 0 or > 100)
                        throw new InvalidDataException($"{source} script '{id}' npc {spl.NpcId} needs chancePercent in 0..100.");
                    var mode = ParseSplendorSpawnMode(source, id, spl.NpcId, spl.SpawnMode);
                    if (!splendorTransforms.TryAdd(spl.NpcId,
                            new SplendorTransformDef(spl.NextNpcId, splChance, mode)))
                        throw new InvalidDataException($"{source} script '{id}' lists npcId {spl.NpcId} twice.");
                }
            }
            else if (id.Equals("Chests", StringComparison.OrdinalIgnoreCase))
            {
                AddNpcIds(source, id, row.ChestNpcIds, chestIds);
                if (row.ChestIsBoxChancePercent is >= 0 and <= 100)
                    chestIsBoxChance = row.ChestIsBoxChancePercent.Value;
                if (row.ChestBoxKeySkillId is > 0)
                    chestBoxKeySkill = row.ChestBoxKeySkillId.Value;
                if (row.ChestDeluxeKeySkillId is > 0)
                    chestDeluxeKeySkill = row.ChestDeluxeKeySkillId.Value;
                if (row.ChestSelfDestructSkillId is > 0)
                    chestSelfDestructSkill = row.ChestSelfDestructSkillId.Value;
                if (row.ChestKeyLevelDecreasePercent is > 0)
                    chestKeyLevelDecrease = row.ChestKeyLevelDecreasePercent.Value;
                if (row.ChestBoxKeyBaseChancePercent is >= 0)
                    chestBoxKeyBase = row.ChestBoxKeyBaseChancePercent.Value;
                if (row.ChestDeluxeKeyBaseChancePercent is >= 0)
                    chestDeluxeKeyBase = row.ChestDeluxeKeyBaseChancePercent.Value;
            }
            else if (id.Equals("HotSprings", StringComparison.OrdinalIgnoreCase))
            {
                if (row.HotSpringsMalariaSkillId is > 0)
                    hotSpringsMalaria = row.HotSpringsMalariaSkillId.Value;
                if (row.HotSpringsDiseaseChancePercent is >= 0 and <= 100)
                    hotSpringsDiseaseChance = row.HotSpringsDiseaseChancePercent.Value;
                if (row.HotSpringsMobs == null)
                    throw new InvalidDataException($"{source} script '{id}' needs hotSpringsMobs.");
                foreach (var mobRow in row.HotSpringsMobs)
                {
                    if (mobRow.NpcId <= 0 || mobRow.DiseaseSkillId <= 0)
                        throw new InvalidDataException($"{source} script '{id}' has invalid hotSpringsMobs row.");
                    if (!hotSpringsIds.Add(mobRow.NpcId))
                        throw new InvalidDataException($"{source} script '{id}' lists npcId {mobRow.NpcId} twice.");
                    if (!hotSpringsDisease.TryAdd(mobRow.NpcId, mobRow.DiseaseSkillId))
                        throw new InvalidDataException($"{source} script '{id}' lists npcId {mobRow.NpcId} twice.");
                }
            }
        }

        if (olMahumLow.Count == 0)
            olMahumLow.Add("Come on, Ill take you on!");

        return new AttackableAiScriptCatalog(
            seeThrough.ToFrozenSet(),
            monasteryGate.ToFrozenSet(),
            monasteryAgg.ToFrozenSet(),
            fleeVictim.ToFrozenSet(),
            fleeElpy.ToFrozenSet(),
            fleeVictimOffset,
            fleeElpyOffset,
            olMahumIds.ToFrozenSet(),
            olMahumFirst,
            olMahumLow,
            olMahumLowRatio,
            olMahumLowChance,
            summonWaves.ToFrozenDictionary(),
            polymorphChatGroups,
            polymorphOnAttack.ToFrozenDictionary(),
            polymorphAngel.ToFrozenDictionary(),
            splendorTransforms.ToFrozenDictionary(),
            chestIds.ToFrozenSet(),
            chestIsBoxChance,
            chestBoxKeySkill,
            chestDeluxeKeySkill,
            chestSelfDestructSkill,
            chestKeyLevelDecrease,
            chestBoxKeyBase,
            chestDeluxeKeyBase,
            hotSpringsIds.ToFrozenSet(),
            hotSpringsDisease.ToFrozenDictionary(),
            hotSpringsMalaria,
            hotSpringsDiseaseChance);
    }

    static SplendorSpawnMode ParseSplendorSpawnMode(string source, string scriptId, int npcId, string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            throw new InvalidDataException($"{source} script '{scriptId}' npc {npcId} needs spawnMode.");
        if (raw.Equals("replace", StringComparison.OrdinalIgnoreCase) || raw == "1")
            return SplendorSpawnMode.Replace;
        if (raw.Equals("clone", StringComparison.OrdinalIgnoreCase) || raw == "2")
            return SplendorSpawnMode.Clone;
        throw new InvalidDataException($"{source} script '{scriptId}' npc {npcId} has unknown spawnMode '{raw}'.");
    }

    static void AddNpcIds(string source, string scriptId, IReadOnlyList<int>? ids, HashSet<int> into)
    {
        if (ids == null)
            return;
        foreach (int npcId in ids)
        {
            if (npcId <= 0)
                throw new InvalidDataException($"{source} script '{scriptId}' lists non-positive npcId {npcId}.");
            if (!into.Add(npcId))
                throw new InvalidDataException($"{source} script '{scriptId}' lists npcId {npcId} twice.");
        }
    }

    public static AttackableAiScriptCatalog Empty { get; } = new(
        FrozenSet<int>.Empty,
        FrozenSet<int>.Empty,
        FrozenSet<int>.Empty,
        FrozenSet<int>.Empty,
        FrozenSet<int>.Empty,
        40,
        200,
        FrozenSet<int>.Empty,
        "I will definitely repay this humiliation!",
        ["Come on, Ill take you on!"],
        0.5,
        50,
        FrozenDictionary<int, SummonMinionWaveDef>.Empty,
        Array.Empty<IReadOnlyList<string>>(),
        FrozenDictionary<int, PolymorphOnAttackDef>.Empty,
        FrozenDictionary<int, int>.Empty,
        FrozenDictionary<int, SplendorTransformDef>.Empty,
        FrozenSet<int>.Empty,
        40,
        2065,
        2229,
        4143,
        40,
        60,
        100,
        FrozenSet<int>.Empty,
        FrozenDictionary<int, int>.Empty,
        4554,
        1);
}

/// <summary>aCis <c>PolymorphingOnAttack</c> row (#1734 PR3).</summary>
public sealed record PolymorphOnAttackDef(int NextNpcId, int HpThresholdPercent, int ChancePercent, int ChatLineGroupIndex);

/// <summary>aCis <c>Splendor</c> transform (#1734 PR3).</summary>
public sealed record SplendorTransformDef(int NextNpcId, int ChancePercent, SplendorSpawnMode SpawnMode);

public enum SplendorSpawnMode
{
    Replace = 1,
    Clone = 2,
}

/// <summary>aCis <c>SummonMinions</c> leader → minion wave (#1734).</summary>
public sealed record SummonMinionWaveDef(
    int[] MinionNpcIds,
    IReadOnlyList<string>? LeaderShoutLines,
    bool MinionsHateAttacker);

sealed class AttackableAiScriptFile
{
    public List<AttackableAiScriptRow>? Scripts { get; set; }
}

sealed class AttackableAiScriptRow
{
    public string? Id { get; set; }
    public string? Status { get; set; }
    public List<int>? NpcIds { get; set; }
    public List<int>? MonasteryWeaponGateNpcIds { get; set; }
    public List<int>? MonasteryAggDamageReactionNpcIds { get; set; }
    public List<int>? FleeingVictimNpcIds { get; set; }
    public List<int>? FleeingElpyNpcIds { get; set; }
    public int? FleeVictimMaxOffset { get; set; }
    public int? FleeElpyMaxOffset { get; set; }
    public string? OlMahumFirstAttackShout { get; set; }
    public List<string>? OlMahumLowHpShouts { get; set; }
    public double? OlMahumLowHpRatio { get; set; }
    public int? OlMahumLowHpShoutChancePercent { get; set; }
    public List<SummonMinionWaveRow>? SummonMinionWaves { get; set; }
    public List<List<string>>? PolymorphOnAttackChatGroups { get; set; }
    public List<PolymorphOnAttackRow>? PolymorphOnAttackRows { get; set; }
    public List<PolymorphAngelPairRow>? PolymorphAngelPairs { get; set; }
    public List<SplendorTransformRow>? SplendorTransforms { get; set; }
    public List<int>? ChestNpcIds { get; set; }
    public int? ChestIsBoxChancePercent { get; set; }
    public int? ChestBoxKeySkillId { get; set; }
    public int? ChestDeluxeKeySkillId { get; set; }
    public int? ChestSelfDestructSkillId { get; set; }
    public int? ChestKeyLevelDecreasePercent { get; set; }
    public int? ChestBoxKeyBaseChancePercent { get; set; }
    public int? ChestDeluxeKeyBaseChancePercent { get; set; }
    public int? HotSpringsMalariaSkillId { get; set; }
    public int? HotSpringsDiseaseChancePercent { get; set; }
    public List<HotSpringsMobRow>? HotSpringsMobs { get; set; }
}

sealed class HotSpringsMobRow
{
    public int NpcId { get; set; }
    public int DiseaseSkillId { get; set; }
}

sealed class SummonMinionWaveRow
{
    public int LeaderNpcId { get; set; }
    public List<int>? MinionNpcIds { get; set; }
    public List<string>? LeaderShoutLines { get; set; }
    public bool? MinionsHateAttacker { get; set; }
}

sealed class PolymorphOnAttackRow
{
    public int NpcId { get; set; }
    public int NextNpcId { get; set; }
    public int? HpThresholdPercent { get; set; }
    public int? ChancePercent { get; set; }
    public int? ChatLineGroupIndex { get; set; }
}

sealed class PolymorphAngelPairRow
{
    public int NpcId { get; set; }
    public int AngelNpcId { get; set; }
}

sealed class SplendorTransformRow
{
    public int NpcId { get; set; }
    public int NextNpcId { get; set; }
    public int? ChancePercent { get; set; }
    public string? SpawnMode { get; set; }
}