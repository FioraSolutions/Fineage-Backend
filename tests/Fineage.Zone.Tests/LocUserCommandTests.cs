using System.Globalization;
using System.Text;
using Fineage.Accounts;
using Fineage.Game.L10n;
using Fineage.Game.Services;
using Fineage.Protocol;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class LocUserCommandTests
{
    const int GludinX = -84_000, GludinY = 150_000, GludinZ = -3_000;
    const int TiX = -84_074, TiY = 243_140, TiZ = -3_700;

    static string Expected(int locId, int x, int y, int z)
    {
        Assert.True(LocSystemMessageCatalog.TryGet(locId, out var entry));
        return LocSystemMessageCatalog.FormatEnglish(entry, x, y, z);
    }

    static SystemMessageMsg LastSys(WorldBench kit) =>
        Assert.IsType<SystemMessageMsg>(kit.Rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage)).Last()[1]);

    [Fact]
    public async Task Talking_Island_loc_sends_the_complete_retail_line()
    {
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        var me = await kit.EnterAsync();
        me.MoveTo(TiX, TiY, TiZ);

        Assert.Null(await kit.World.TryUserCommandAsync(me.Session, UserCommandProtocol.Loc, CancellationToken.None));
        var line = LastSys(kit);
        Assert.Equal(910, line.Id);
        Assert.Equal(Expected(910, TiX, TiY, TiZ), line.Text);
    }

    [Fact]
    public async Task Gludin_loc_sends_the_complete_retail_line()
    {
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        var me = await kit.EnterAsync();
        me.MoveTo(GludinX, GludinY, GludinZ);

        Assert.Null(await kit.World.TryUserCommandAsync(me.Session, UserCommandProtocol.Loc, CancellationToken.None));
        var line = LastSys(kit);
        Assert.Equal(911, line.Id);
        Assert.Equal(Expected(911, GludinX, GludinY, GludinZ), line.Text);
    }

    [Fact]
    public async Task Negative_coordinates_appear_in_X_Y_Z_order()
    {
        const int x = -84_318, y = 244_579, z = -3_730;
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        var me = await kit.EnterAsync();
        me.MoveTo(x, y, z);

        Assert.Null(await kit.World.TryUserCommandAsync(me.Session, UserCommandProtocol.Loc, CancellationToken.None));
        var line = LastSys(kit);
        Assert.Equal(Expected(line.Id, x, y, z), line.Text);
    }

    [Fact]
    public async Task Russian_locale_replaces_words_but_keeps_coordinate_numbers()
    {
        var store = MemoryAccountStore.InMemory();
        Assert.Equal(AddAccountStatus.Created, store.TryAddAccount("ruuser", "h", "s", 1, null));
        Assert.True(store.TrySetLanguage("ruuser", "ru"));

        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, store: store);
        var me = await kit.EnterAsync(account: "ruuser");
        me.MoveTo(TiX, TiY, TiZ);
        me.Session.SetLanguage("ru");

        Assert.Null(await kit.World.TryUserCommandAsync(me.Session, UserCommandProtocol.Loc, CancellationToken.None));
        var line = LastSys(kit);
        Assert.Contains(TiX.ToString(CultureInfo.InvariantCulture), line.Text, StringComparison.Ordinal);
        Assert.Contains("Местоположение", line.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Near Talking Island", line.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unknown_locId_logs_error_and_falls_back_to_plain_coordinates()
    {
        const string json = """
            {
              "defaultRegion": "orphan_grid",
              "regions": [
                {
                  "name": "orphan_grid",
                  "town": "Orphan",
                  "castle": 0,
                  "locId": 88888,
                  "maps": [[21, 19]],
                  "respawnPoints": [{ "x": 0, "y": 0, "z": 0, "kind": "normal" }]
                }
              ]
            }
            """;
        var regions = MapRegionCatalog.Parse(json, "test-orphan-loc");
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, mapRegions: regions);
        var me = await kit.EnterAsync();
        me.MoveTo(TiX, TiY, TiZ);

        Assert.Null(await kit.World.TryUserCommandAsync(me.Session, UserCommandProtocol.Loc, CancellationToken.None));
        var line = LastSys(kit);
        Assert.Equal(ChatProtocol.SystemPlain, line.Id);
        Assert.Equal(LocSystemMessageCatalog.FormatFallbackCoordinates(TiX, TiY, TiZ), line.Text);
    }
}