using System.Text.Json;
using Fineage.Game.Services;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class L10nStringsParityTests
{
    static string DataRoot()
    {
        string? mapFile = TeleportCatalog.FindFile(MapRegionCatalog.FileName)
            ?? throw new InvalidOperationException("map-regions.json not found");
        return Path.GetDirectoryName(mapFile)
            ?? throw new InvalidOperationException("map-regions.json has no directory");
    }

    [Fact]
    public void Russian_strings_json_has_the_same_keys_as_English()
    {
        string enPath = Path.Combine(DataRoot(), "l10n", "en", "strings.json");
        string ruPath = Path.Combine(DataRoot(), "l10n", "ru", "strings.json");
        var en = ReadKeys(enPath);
        var ru = ReadKeys(ruPath);
        var missingInRu = en.Except(ru, StringComparer.Ordinal).OrderBy(static k => k, StringComparer.Ordinal).ToList();
        var extraInRu = ru.Except(en, StringComparer.Ordinal).OrderBy(static k => k, StringComparer.Ordinal).ToList();
        Assert.True(missingInRu.Count == 0, "missing in ru: " + string.Join(", ", missingInRu));
        Assert.True(extraInRu.Count == 0, "extra in ru: " + string.Join(", ", extraInRu));
    }

    static HashSet<string> ReadKeys(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        Assert.Equal(JsonValueKind.Object, doc.RootElement.ValueKind);
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in doc.RootElement.EnumerateObject())
        {
            Assert.Equal(JsonValueKind.String, property.Value.ValueKind);
            keys.Add(property.Name);
        }

        return keys;
    }
}