using System.Text.Json;

namespace Fineage.Game.Services;

public sealed class NpcScriptRegistry
{
    public const string FileName = "npc-scripts.json";
    static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };
    readonly Dictionary<string, NpcScriptEntry> _byId;
    NpcScriptRegistry(Dictionary<string, NpcScriptEntry> byId) => _byId = byId;
    public bool Knows(string scriptId) => !string.IsNullOrWhiteSpace(scriptId) && _byId.ContainsKey(scriptId.Trim());
    public bool TryGet(string scriptId, out NpcScriptEntry entry)
    {
        entry = default!;
        if (string.IsNullOrWhiteSpace(scriptId)) return false;
        return _byId.TryGetValue(scriptId.Trim(), out entry);
    }

    /// <summary>
    /// The first <c>implemented</c> script whose <c>npcIds</c> list names <paramref name="npcId"/>
    /// (the single source for ids a script owns — e.g. <c>HealerTrainer</c>).
    /// </summary>
    public bool TryScriptForNpc(int npcId, out NpcScriptEntry entry)
    {
        foreach (var candidate in _byId.Values)
        {
            if (candidate.Status.Equals("implemented", StringComparison.OrdinalIgnoreCase) &&
                candidate.NpcIds.Contains(npcId))
            {
                entry = candidate;
                return true;
            }
        }

        entry = default!;
        return false;
    }

    /// <summary>True when the script named <paramref name="scriptId"/> lists <paramref name="npcId"/> in its <c>npcIds</c>.</summary>
    public bool HandlesNpc(string scriptId, int npcId) =>
        TryGet(scriptId, out var entry) && entry.NpcIds.Contains(npcId);
    public static NpcScriptRegistry LoadDefault()
    {
        var path = TeleportCatalog.FindFile(FileName) ?? throw new FileNotFoundException($"Could not find data/{FileName}.");
        return Parse(File.ReadAllText(path), path);
    }
    public static NpcScriptRegistry Parse(string json, string source)
    {
        var file = JsonSerializer.Deserialize<NpcScriptFile>(json, JsonOptions) ?? throw new InvalidDataException($"{source} was empty.");
        if (file.Scripts == null)
            throw new InvalidDataException($"{source} needs a scripts array.");
        var map = new Dictionary<string, NpcScriptEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in file.Scripts)
        {
            if (string.IsNullOrWhiteSpace(row.Id))
                throw new InvalidDataException($"{source} has a script row with no id.");
            if (string.IsNullOrWhiteSpace(row.Pipeline))
                throw new InvalidDataException($"{source} script '{row.Id}' has no pipeline.");
            if (string.IsNullOrWhiteSpace(row.Status))
                throw new InvalidDataException($"{source} script '{row.Id}' has no status.");
            string id = row.Id.Trim();
            var npcIds = new HashSet<int>();
            if (row.NpcIds != null)
            {
                foreach (int npcId in row.NpcIds)
                {
                    if (npcId <= 0)
                        throw new InvalidDataException($"{source} script '{id}' lists a non-positive npcId {npcId}.");
                    if (!npcIds.Add(npcId))
                        throw new InvalidDataException($"{source} script '{id}' lists npcId {npcId} twice.");
                }
            }

            if (!map.TryAdd(id, new NpcScriptEntry(id, row.Pipeline.Trim(), row.Status.Trim(), row.MobiusRef ?? "",
                    npcIds.Count == 0 ? [] : npcIds)))
                throw new InvalidDataException($"{source} lists script '{id}' twice.");
        }

        return new NpcScriptRegistry(map);
    }
}
public readonly record struct NpcScriptEntry(string Id, string Pipeline, string Status, string MobiusRef,
    IReadOnlySet<int> NpcIds);
sealed class NpcScriptFile { public List<NpcScriptRow>? Scripts { get; set; } }
sealed class NpcScriptRow
{
    public string? Id { get; set; }
    public string? Pipeline { get; set; }
    public string? Status { get; set; }
    public string? MobiusRef { get; set; }
    public List<int>? NpcIds { get; set; }
}
