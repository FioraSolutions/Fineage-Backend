using System.Text.Json;
using Fineage.Game;
using Fineage.Zone.Npcs;

namespace Fineage.Zone.Spawns;

/// <summary>
/// Loads Interlude-style fixed spawn rows from <c>data/spawns/*.json</c> (Mobius spawnlist subset).
/// Rows that omit name, attackable, hp, or speeds take those from <see cref="NpcCatalog"/>.
/// Inline values, such as the Cedric gremlin rows, win.
/// </summary>
public sealed class SpawnCatalog
{
    /// <summary>
    /// Unit-test / selftest single-map id (Cedric hall). Hosted Zone never uses this alone —
    /// <see cref="Program"/> loads every enabled map by default.
    /// </summary>
    public const string DefaultMapId = "ti_cedric";

    /// <summary>Alias for <see cref="DefaultMapId"/> — Cedric hall for Gremlin smoke only.</summary>
    public const string SmokeMapId = DefaultMapId;

    public const string TalkingIslandVillageMapId = "ti_village";

    /// <summary>Two gremlin rows for smoke/QA; disabled on the live host like <see cref="SmokeMapId"/>.</summary>
    public const string TalkingIslandVillageRoadMapId = "ti_village_road";

    public const string SpawnsDirectoryName = "spawns";

    /// <summary>Hardcoded Q998 smoke villagers from <see cref="TalkingIsland.Villagers"/> (Cedric anchor).</summary>
    public static ReadOnlySpan<int> SmokeBootstrapQuestNpcObjectIds => [50_010, 50_011];

    /// <summary>
    /// Spawn JSON present in the datapack but not part of retail Mobius world coverage on a live host. Loaded only when
    /// a test/smoke host opts in (single active map, <c>FINEAGE_ZONE_MAPS</c>, or <c>FINEAGE_ZONE_EXTRA_MAPS</c>).
    /// </summary>
    public static bool IsOptInOnlyMap(string mapId)
    {
        if (string.IsNullOrWhiteSpace(mapId))
            return false;
        if (mapId.StartsWith("loadtest_", StringComparison.Ordinal))
            return true;
        return string.Equals(mapId, SmokeMapId, StringComparison.Ordinal)
            || string.Equals(mapId, TalkingIslandVillageRoadMapId, StringComparison.Ordinal);
    }

    /// <summary>Every spawn object id from maps that must not materialize on a default live host.</summary>
    public static IReadOnlySet<int> OptInOnlySpawnObjectIds(SpawnCatalog catalog)
    {
        var ids = new HashSet<int>();
        foreach (var (mapId, map) in catalog.Maps)
        {
            if (!IsOptInOnlyMap(mapId))
                continue;
            foreach (var row in map.Npcs)
                ids.Add(row.ObjectId);
        }

        foreach (int id in SmokeBootstrapQuestNpcObjectIds)
            ids.Add(id);
        return ids;
    }

    static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    SpawnCatalog(IReadOnlyDictionary<string, SpawnMapDefinition> maps)
    {
        Maps = maps;
    }

    public static SpawnCatalog From(IReadOnlyDictionary<string, SpawnMapDefinition> maps) =>
        new(maps ?? throw new ArgumentNullException(nameof(maps)));

    public IReadOnlyDictionary<string, SpawnMapDefinition> Maps { get; }

    public SpawnMapDefinition GetMap(string mapId)
    {
        if (!Maps.TryGetValue(mapId, out var map))
            throw new KeyNotFoundException($"Spawn map '{mapId}' is not in the catalog.");
        return map;
    }

    public static SpawnCatalog Load(string dataDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        var spawnsDir = Path.Combine(dataDirectory, SpawnsDirectoryName);
        if (!Directory.Exists(spawnsDir))
            throw new DirectoryNotFoundException($"Spawn data directory not found: {spawnsDir}");

        var templates = NpcCatalog.Load(dataDirectory);
        var pending = new List<PendingMap>();
        var mapIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (string path in Directory.EnumerateFiles(spawnsDir, "*.json").OrderBy(Path.GetFileName, StringComparer.Ordinal))
        {
            var map = ReadPending(path);
            if (!mapIds.Add(map.MapId))
                throw new InvalidDataException($"Duplicate spawn map id '{map.MapId}' in {path}.");
            pending.Add(map);
        }

        if (pending.Count == 0)
            throw new InvalidDataException($"No spawn maps under {spawnsDir}.");

        var ids = new NpcObjectIdAllocator();
        foreach (var map in pending)
        {
            foreach (var row in map.Npcs)
            {
                if (row.ObjectId is not int objectId)
                    continue;
                try
                {
                    ids.Reserve(objectId);
                }
                catch (Exception ex) when (ex is ArgumentOutOfRangeException or InvalidOperationException)
                {
                    throw new InvalidDataException(
                        $"{map.Path} object {objectId} is outside the NPC id range or duplicated.",
                        ex);
                }
            }
        }

        var maps = new Dictionary<string, SpawnMapDefinition>(StringComparer.Ordinal);
        foreach (var map in pending)
        {
            var npcs = new List<SpawnNpcDefinition>(map.Npcs.Count);
            foreach (var row in map.Npcs)
            {
                if (!templates.ById.TryGetValue(row.NpcId, out var template))
                    throw new InvalidDataException($"{map.Path} object references missing npc template {row.NpcId}.");

                int objectId = row.ObjectId ?? Allocate(ids, map.Path);
                string name = string.IsNullOrWhiteSpace(row.Name) ? template.Name : row.Name.Trim();
                if (string.IsNullOrWhiteSpace(name))
                    throw new InvalidDataException($"{map.Path} npc {row.NpcId} needs a name.");

                int maxHp = row.MaxHp ?? template.Hp;
                if (maxHp < 1)
                    throw new InvalidDataException($"{map.Path} object {objectId} needs maxHp.");
                if (row.RespawnDelaySeconds < 0)
                    throw new InvalidDataException($"{map.Path} object {objectId} has negative respawnDelaySeconds.");
                if (row.RespawnRandomSeconds < 0)
                    throw new InvalidDataException($"{map.Path} object {objectId} has negative respawnRandomSeconds.");

                var period = SpawnPeriodOfDayParse.Parse(row.PeriodOfDay);
                var territory = ParseTerritory(map.Path, objectId, row.Territory);
                var def = FromTemplate(
                    objectId,
                    template,
                    row.X,
                    row.Y,
                    row.Z,
                    row.Heading,
                    name,
                    maxHp,
                    row.Attackable ?? template.Attackable,
                    Speed(row.RunSpeed, template.RunSpeed, 80f),
                    Speed(row.WalkSpeed, template.WalkSpeed, 40f),
                    Math.Max(0, row.RespawnDelaySeconds),
                    Math.Max(0, row.RespawnRandomSeconds),
                    periodOfDay: period,
                    spawnTerritory: territory);
                if (row.Aggressive is bool aggressive)
                    def = def with { Aggressive = aggressive };
                if (row.AggroRange is int aggroRange && aggroRange > 0)
                    def = def with { AggroRange = aggroRange };
                npcs.Add(def);
            }

            maps.Add(map.MapId, new SpawnMapDefinition(map.MapId, map.Enabled, npcs));
        }

        return new SpawnCatalog(maps);
    }

    /// <summary>
    /// One spawn row straight from an npcs.json template: the datapack rows above and the dynamic siege spawns
    /// (towers, castle guards, headquarters) share this so stats never drift between the two.
    /// </summary>
    internal static SpawnNpcDefinition FromTemplate(
        int objectId,
        NpcTemplate template,
        int x,
        int y,
        int z,
        int heading,
        string? name = null,
        int? maxHp = null,
        bool? attackable = null,
        float? runSpeed = null,
        float? walkSpeed = null,
        int respawnDelaySeconds = 0,
        int respawnRandomSeconds = 0,
        SpawnPeriodOfDay periodOfDay = SpawnPeriodOfDay.Any,
        SpawnTerritoryDefinition? spawnTerritory = null) => new(
        objectId,
        template.NpcId,
        string.IsNullOrWhiteSpace(name) ? template.Name : name,
        x,
        y,
        z,
        heading,
        attackable ?? template.Attackable,
        maxHp ?? Math.Max(1, template.Hp),
        runSpeed ?? (template.RunSpeed > 0 ? template.RunSpeed : 80f),
        walkSpeed ?? (template.WalkSpeed > 0 ? template.WalkSpeed : 40f),
        respawnDelaySeconds,
        respawnRandomSeconds,
        template.Title,
        template.Type,
        Math.Max(1, template.Level),
        template.Exp,
        template.Sp,
        template.PAtk,
        template.PDef,
        template.AttackSpeed,
        template.CastSpeed,
        template.Accuracy,
        template.Evasion,
        template.Critical,
        template.RandomDamage,
        template.Dex,
        template.Str,
        template.ShieldDef,
        template.ShieldRate,
        template.MAtk,
        template.MDef,
        template.AttackRange,
        template.Aggressive,
        template.AggroRange,
        template.ClanHelpRange,
        template.Clans,
        template.IgnoreNpcIds,
        template.HpRegen,
        template.MpRegen,
        Math.Max(0, template.Mp),
        template.SoulShot,
        template.SoulShotChance,
        template.SpiritShot,
        template.SpiritShotChance,
        template.DefenceTraits,
        template.AiSkills,
        template.MinSkillChance,
        template.MaxSkillChance,
        template.AttackType,
        template.Rhand,
        template.Lhand,
        periodOfDay,
        template.Lethalable,
        SpawnTerritory: spawnTerritory);

    public static SpawnCatalog LoadDefault()
    {
        var directory = GameDataPaths.FindDataDirectory(AppContext.BaseDirectory)
            ?? GameDataPaths.FindDataDirectory(Directory.GetCurrentDirectory());
        if (directory == null)
        {
            throw new DirectoryNotFoundException(
                "Could not find data/spawns. Pass the data directory to SpawnCatalog.Load.");
        }

        return Load(directory);
    }

    static int Allocate(NpcObjectIdAllocator ids, string path)
    {
        try
        {
            return ids.Next();
        }
        catch (InvalidOperationException ex)
        {
            throw new InvalidDataException($"{path} could not allocate an NPC object id.", ex);
        }
    }

    static float Speed(float? row, float template, float fallbackWhenNonPositive)
    {
        if (row == null)
            return template > 0 ? template : fallbackWhenNonPositive;
        return row.Value > 0 ? row.Value : fallbackWhenNonPositive;
    }

    static SpawnTerritoryDefinition? ParseTerritory(string path, int objectId, TerritoryDto? dto)
    {
        if (dto == null)
            return null;
        if (dto.Nodes is not { Count: >= 3 })
            throw new InvalidDataException($"{path} object {objectId} territory needs at least three nodes.");
        var nodes = dto.Nodes.Select(n => (n.X, n.Y)).ToList();
        IReadOnlyList<IReadOnlyList<(int X, int Y)>>? banned = null;
        if (dto.Banned is { Count: > 0 })
        {
            banned = dto.Banned
                .Select(ring =>
                {
                    if (ring is not { Count: >= 3 })
                        throw new InvalidDataException($"{path} object {objectId} banned territory ring needs >= 3 nodes.");
                    return (IReadOnlyList<(int X, int Y)>)ring.Select(n => (n.X, n.Y)).ToList();
                })
                .ToList();
        }

        var territory = new SpawnTerritoryDefinition(nodes, dto.MinZ, dto.MaxZ, banned);
        territory.ValidateOrThrow($"{path} object {objectId}");
        return territory;
    }

    static PendingMap ReadPending(string path)
    {
        MapFileDto file;
        try
        {
            file = JsonSerializer.Deserialize<MapFileDto>(File.ReadAllText(path), JsonOptions)
                ?? throw new InvalidDataException($"{path} was empty.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"Could not read {path}.", ex);
        }

        if (string.IsNullOrWhiteSpace(file.MapId))
            throw new InvalidDataException($"{path} needs mapId.");
        if (file.Npcs == null || file.Npcs.Count == 0)
            throw new InvalidDataException($"{path} has no npcs.");

        var npcs = new List<PendingNpc>(file.Npcs.Count);
        foreach (var row in file.Npcs)
        {
            if (row.NpcId <= 0)
                throw new InvalidDataException($"{path} has a row with no npcId.");
            if (row.ObjectId is int explicitId && explicitId <= 0)
                throw new InvalidDataException($"{path} has a non-positive objectId.");
            npcs.Add(new PendingNpc(
                row.ObjectId,
                row.NpcId,
                row.Name,
                row.X,
                row.Y,
                row.Z,
                row.Heading,
                row.Attackable,
                row.MaxHp,
                row.RunSpeed,
                row.WalkSpeed,
                row.RespawnDelaySeconds,
                row.RespawnRandomSeconds,
                row.PeriodOfDay,
                row.Aggressive,
                row.AggroRange,
                row.Territory));
        }

        return new PendingMap(path, file.MapId.Trim(), file.Enabled, npcs);
    }

    sealed record PendingMap(string Path, string MapId, bool Enabled, List<PendingNpc> Npcs);

    sealed record PendingNpc(
        int? ObjectId,
        int NpcId,
        string? Name,
        int X,
        int Y,
        int Z,
        int Heading,
        bool? Attackable,
        int? MaxHp,
        float? RunSpeed,
        float? WalkSpeed,
        int RespawnDelaySeconds,
        int RespawnRandomSeconds,
        string? PeriodOfDay,
        bool? Aggressive,
        int? AggroRange,
        TerritoryDto? Territory);

    sealed class MapFileDto
    {
        public string? MapId { get; set; }
        public bool Enabled { get; set; } = true;
        public List<NpcRowDto>? Npcs { get; set; }
    }

    sealed class NpcRowDto
    {
        public int? ObjectId { get; set; }
        public int NpcId { get; set; }
        public string? Name { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        public int Z { get; set; }
        public int Heading { get; set; }
        public bool? Attackable { get; set; }
        public int? MaxHp { get; set; }
        public float? RunSpeed { get; set; }
        public float? WalkSpeed { get; set; }
        public int RespawnDelaySeconds { get; set; } = 60;
        public int RespawnRandomSeconds { get; set; }
        public string? PeriodOfDay { get; set; }
        public bool? Aggressive { get; set; }
        public int? AggroRange { get; set; }
        public TerritoryDto? Territory { get; set; }
    }

    sealed class TerritoryDto
    {
        public int MinZ { get; set; }
        public int MaxZ { get; set; }
        public List<NodeDto>? Nodes { get; set; }
        public List<List<NodeDto>>? Banned { get; set; }
    }

    sealed class NodeDto
    {
        public int X { get; set; }
        public int Y { get; set; }
    }
}

/// <summary>Shared helper so spawn and item loaders resolve the same <c>data/</c> root.</summary>
internal static class GameDataPaths
{
    internal static string? FindDataDirectory(string start)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(start);
        var dir = new DirectoryInfo(Path.GetFullPath(start));
        while (dir != null)
        {
            var data = Path.Combine(dir.FullName, "data");
            if (Directory.Exists(Path.Combine(data, SpawnCatalog.SpawnsDirectoryName)))
                return data;
            if (File.Exists(Path.Combine(data, GameData.ItemsFileName)))
                return data;
            dir = dir.Parent;
        }

        return null;
    }
}
