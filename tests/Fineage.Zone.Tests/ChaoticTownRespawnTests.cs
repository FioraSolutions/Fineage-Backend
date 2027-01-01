using Fineage.Game.Services;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>aCis karma town restart / Scroll of Escape share <see cref="MapRegionCatalog.ResolveTownRespawn"/>.</summary>
public sealed class ChaoticTownRespawnTests
{
    const int ScrollOfEscape = 736;

    static MapRegion RespawnRegion(MapRegionCatalog catalog, ZoneWorld world, ZoneEntity player)
    {
        var flags = world.ZoneRules.Query(player.X, player.Y, player.Z, player.Race);
        if (!string.IsNullOrEmpty(flags.RespawnPoint) && catalog.ByName(flags.RespawnPoint) is { } named)
            return named;
        return catalog.At(player.X, player.Y) ?? catalog.Fallback;
    }

    static bool LandsOnChaotic(MapRegion region, ZoneEntity player) =>
        region.RespawnPoints.Any(pt => pt.IsChaotic && pt.X == player.X && pt.Y == player.Y && pt.Z == player.Z);

    static bool LandsOnNormal(MapRegion region, ZoneEntity player) =>
        region.RespawnPoints.Any(pt => !pt.IsChaotic && pt.Kind == "normal" && pt.X == player.X && pt.Y == player.Y && pt.Z == player.Z);

    [Fact]
    public async Task Pk_revive_to_village_lands_on_chaotic_spawn()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync(classId: 25, level: 10);
        var regions = MapRegionCatalog.LoadDefault();
        var town = RespawnRegion(regions, kit.World, player);
        player.Karma = 240;

        Assert.True(kit.World.TrySetPlayerDead(player.ObjectId, true));
        Assert.Null(await kit.World.TryReviveAsync(session, DeathProtocol.ReviveToVillage, CancellationToken.None));

        Assert.True(LandsOnChaotic(town, player));
        Assert.False(LandsOnNormal(town, player));
    }

    [Fact]
    public async Task Clean_karma_revive_to_village_lands_on_normal_spawn()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync(classId: 25, level: 10);
        var regions = MapRegionCatalog.LoadDefault();
        var town = RespawnRegion(regions, kit.World, player);
        player.Karma = 0;

        Assert.True(kit.World.TrySetPlayerDead(player.ObjectId, true));
        Assert.Null(await kit.World.TryReviveAsync(session, DeathProtocol.ReviveToVillage, CancellationToken.None));

        Assert.True(LandsOnNormal(town, player));
        Assert.False(LandsOnChaotic(town, player));
    }

    [Fact]
    public async Task Pk_scroll_of_escape_lands_on_chaotic_spawn()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync(classId: 25, level: 10);
        var regions = MapRegionCatalog.LoadDefault();
        var town = RespawnRegion(regions, kit.World, player);
        player.Karma = 500;
        int beforeX = player.X, beforeY = player.Y;
        int scroll;
        lock (kit.World)
        {
            scroll = player.Inventory!.Add(ScrollOfEscape, 1).ObjectId;
            player.Inventory.DiscardChanges();
        }

        Assert.Null(await kit.World.TryUseItemAsync(session, scroll, CancellationToken.None));
        await kit.World.CompleteCastNowAsync(session);

        Assert.True(LandsOnChaotic(town, player));
        if (!town.RespawnPoints.Any(pt => !pt.IsChaotic && pt.Kind == "normal" && pt.X == beforeX && pt.Y == beforeY))
            Assert.NotEqual((beforeX, beforeY), (player.X, player.Y));
    }
}