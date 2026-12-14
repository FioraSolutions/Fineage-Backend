using Fineage.Protocol;
using Fineage.Zone.Net;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>Mobius NewbieTravelToken on the Elven Village Newbie Guide (30599).</summary>
public sealed class NewbieTravelTokenTests
{
    /// <summary>The page the guide last sent: the fanned-out <c>NpcHtml</c>, the string the client renders.</summary>
    static string LastPage(NetBridgeRecorder rec) => Assert.IsType<NpcHtmlMsg>(rec.LastHtml()).Html;

    [Fact]
    public async Task Talk_serves_the_guide_page_or_cant_travel_at_twenty()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var rec = kit.Record();
        var (session, elf) = await kit.EnterAsync(classId: 18);
        elf.Level = 10;
        Assert.Null(kit.World.VillageMasterForTest(session, 30599, "NewbieTravelToken", ""));
        Assert.Contains("Quest NewbieTravelToken 30600", LastPage(rec));

        elf.Level = 20;
        kit.World.VillageMasterForTest(session, 30599, "NewbieTravelToken", "");
        Assert.DoesNotContain("Quest NewbieTravelToken 30600", LastPage(rec));
        Assert.DoesNotContain("not implemented", LastPage(rec));
    }

    [Fact]
    public async Task Trip_takes_one_token_and_needs_one()
    {
        // Default spawns put elven-village NPCs in the world so the destination counts as loaded.
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Fineage.Zone.Spawns.SpawnCatalog.LoadDefault(), "elven_village");
        var rec = kit.Record();
        var (session, elf) = await kit.EnterAsync(classId: 18);
        elf.Level = 10;
        kit.World.VillageMasterForTest(session, 30599, "NewbieTravelToken", "30599");
        Assert.Equal(0, elf.Inventory!.CountOf(8542)); // no token: refused, nothing taken

        elf.Inventory.Add(8542, 2);
        Assert.Null(kit.World.VillageMasterForTest(session, 30599, "NewbieTravelToken", "30599"));
        Assert.True(elf.Inventory.CountOf(8542) == 1);
        Assert.Equal(1, elf.Inventory.CountOf(8542));
        Assert.InRange(elf.X, 45470 - 200, 45470 + 200);

        kit.World.VillageMasterForTest(session, 30599, "NewbieTravelToken", "30601");
        Assert.Equal(1, elf.Inventory.CountOf(8542)); // Dwarven Village not loaded: token kept
        Assert.Contains("not on a loaded map", LastPage(rec));

        elf.Level = 20;
        kit.World.VillageMasterForTest(session, 30599, "NewbieTravelToken", "30599");
        Assert.Equal(1, elf.Inventory.CountOf(8542));
    }
}
