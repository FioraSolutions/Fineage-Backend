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
        FrozenSet<int> monasteryAggDamageReactionNpcIds)
    {
        SeeThroughSilentMoveNpcIds = seeThroughSilentMoveNpcIds;
        MonasteryWeaponGateNpcIds = monasteryWeaponGateNpcIds;
        MonasteryAggDamageReactionNpcIds = monasteryAggDamageReactionNpcIds;
    }

    public FrozenSet<int> SeeThroughSilentMoveNpcIds { get; }
    public FrozenSet<int> MonasteryWeaponGateNpcIds { get; }
    public FrozenSet<int> MonasteryAggDamageReactionNpcIds { get; }

    public bool SeeThroughSilentMove(int npcId) => SeeThroughSilentMoveNpcIds.Contains(npcId);
    public bool MonasteryWeaponGate(int npcId) => MonasteryWeaponGateNpcIds.Contains(npcId);
    public bool MonasteryAggDamageReaction(int npcId) => MonasteryAggDamageReactionNpcIds.Contains(npcId);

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
        }

        return new AttackableAiScriptCatalog(
            seeThrough.ToFrozenSet(),
            monasteryGate.ToFrozenSet(),
            monasteryAgg.ToFrozenSet());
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
        FrozenSet<int>.Empty);
}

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
}