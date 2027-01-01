using System.Text.Json;
using Fineage.Game;
using Xunit;

namespace Fineage.Game.Tests;

static class AcisBowMpFixture
{
    public static int MpConsume(int itemId)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "acis-bow-mp-consume.json");
        if (!File.Exists(path))
        {
            path = Path.GetFullPath(Path.Combine(
                Directory.GetCurrentDirectory(),
                "..", "Fineage.Zone.Tests", "Fixtures", "acis-bow-mp-consume.json"));
        }

        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        if (!doc.RootElement.GetProperty("bows").TryGetProperty(itemId.ToString(), out var row))
            throw new InvalidOperationException($"aCis bow mp_consume missing for item {itemId}");
        return row.GetInt32();
    }
}

/// <summary>items.json bow <c>mpConsume</c> matches aCis Interlude 382 weapon templates (XML oracle).</summary>
public sealed class AcisBowMpConsumeDataTests
{
    [Theory]
    [InlineData(13)]
    [InlineData(271)]
    [InlineData(282)]
    public void Bow_mp_consume_in_items_json_matches_acis(int itemId)
    {
        int expected = AcisBowMpFixture.MpConsume(itemId);
        var template = GameData.LoadDefault().Items.Get(itemId);
        Assert.Equal(WeaponType.Bow, template.WeaponType);
        Assert.Equal(expected, template.MpConsume);
    }
}