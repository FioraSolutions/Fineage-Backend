using System.Text.Json;

namespace Fineage.Zone.Tests;

/// <summary>aCis bow <c>mp_consume</c> per weapon id (from pinned SVN XML via <c>scripts/sync_acis_bow_mp_consume.py</c>).</summary>
static class AcisBowMpOracle
{
    static readonly IReadOnlyDictionary<int, int> ById = Load();

    public static int MpConsume(int itemId) =>
        ById.TryGetValue(itemId, out int mp)
            ? mp
            : throw new InvalidOperationException($"aCis bow mp_consume missing for item {itemId} in Fixtures/acis-bow-mp-consume.json");

    static IReadOnlyDictionary<int, int> Load()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "acis-bow-mp-consume.json");
        if (!File.Exists(path))
        {
            path = Path.GetFullPath(Path.Combine(
                Directory.GetCurrentDirectory(),
                "..", "..", "..", "Fixtures", "acis-bow-mp-consume.json"));
        }

        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var map = new Dictionary<int, int>();
        foreach (var prop in doc.RootElement.GetProperty("bows").EnumerateObject())
            map[int.Parse(prop.Name)] = prop.Value.GetInt32();
        return map;
    }
}