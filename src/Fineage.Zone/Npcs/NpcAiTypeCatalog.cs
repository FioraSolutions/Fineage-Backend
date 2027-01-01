using System.Collections.Frozen;
using System.Text.Json;
using Fineage.Zone.Spawns;

namespace Fineage.Zone.Npcs;

/// <summary>Loads <c>data/npc-ai-types.json</c> (from <c>tools/import_acis_npc_ai_types.py</c>).</summary>
public sealed class NpcAiTypeCatalog
{
    public const string FileName = "npc-ai-types.json";

    static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    static readonly object CacheGate = new();
    static string? _cacheKey;
    static NpcAiTypeCatalog? _cache;

    NpcAiTypeCatalog(IReadOnlyDictionary<int, NpcAiType> byId) => ById = byId;

    public IReadOnlyDictionary<int, NpcAiType> ById { get; }

    public NpcAiType Require(int npcId)
    {
        if (!ById.TryGetValue(npcId, out var aiType))
            throw Fineage.Game.RequiredData.Required.Missing(
                Fineage.Game.RequiredData.RequiredDataKind.Npc,
                npcId,
                $"NPC {npcId} missing from {FileName} (run tools/import_acis_npc_ai_types.py)");
        return aiType;
    }

    public bool TryGet(int npcId, out NpcAiType aiType) => ById.TryGetValue(npcId, out aiType);

    public static NpcAiTypeCatalog LoadDefault()
    {
        var directory = GameDataPaths.FindDataDirectory(AppContext.BaseDirectory)
                        ?? GameDataPaths.FindDataDirectory(Directory.GetCurrentDirectory());
        if (directory == null)
            throw new DirectoryNotFoundException($"Could not find data/{FileName}.");
        return Load(directory);
    }

    public static NpcAiTypeCatalog Load(string dataDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        var path = Path.GetFullPath(Path.Combine(dataDirectory, FileName));
        if (!File.Exists(path))
            throw new FileNotFoundException($"NPC AI type file not found: {path}", path);

        var key = path + "|" + File.GetLastWriteTimeUtc(path).Ticks;
        lock (CacheGate)
        {
            if (_cache != null && _cacheKey == key)
                return _cache;
            var loaded = Read(path);
            _cache = loaded;
            _cacheKey = key;
            return loaded;
        }
    }

    public static NpcAiTypeCatalog Empty { get; } = new(FrozenDictionary<int, NpcAiType>.Empty);

    static NpcAiTypeCatalog Read(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var map = new Dictionary<int, NpcAiType>();
        foreach (var row in doc.RootElement.GetProperty("npcs").EnumerateArray())
        {
            int id = row.GetProperty("npcId").GetInt32();
            var aiType = row.GetProperty("aiType").GetString() switch
            {
                "DEFAULT" => NpcAiType.Default,
                "ARCHER" => NpcAiType.Archer,
                "MAGE" => NpcAiType.Mage,
                "HEALER" => NpcAiType.Healer,
                "CORPSE" => NpcAiType.Corpse,
                var other => throw new InvalidDataException(
                    $"npc-ai-types.json npcId={id} has unknown aiType '{other}'"),
            };
            map[id] = aiType;
        }

        return new NpcAiTypeCatalog(map.ToFrozenDictionary());
    }
}