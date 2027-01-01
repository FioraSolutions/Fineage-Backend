using Fineage.Game.Services;
using Fineage.Protocol;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class MissQueenCouponTests
{
    static string LastPage(NetBridgeRecorder rec) => Assert.IsType<NpcHtmlMsg>(rec.LastHtml()).Html;

    [Fact]
    public async Task First_talk_opens_miss_queen_menu()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var rec = kit.Record();
        var (session, _) = await kit.EnterAsync();
        Assert.Null(kit.World.NpcScriptBypass(session, 31760, NewbieCouponCatalog.ScriptId, ""));
        Assert.Contains("Apprentice", LastPage(rec), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("317606001", LastPage(rec));
    }

    [Fact]
    public async Task Apprentice_coupon_granted_once_for_eligible_novice()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var rec = kit.Record();
        var (session, player) = await kit.EnterAsync(classId: 0);
        player.Level = 10;
        Assert.Null(kit.World.NpcScriptBypass(session, 31760, NewbieCouponCatalog.ScriptId, "newbie_give_coupon"));
        Assert.Contains("Apprentice", LastPage(rec), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, player.Inventory!.CountOf(7832));
        Assert.Equal(NewbieCouponCatalog.ApprenticeCouponBit, player.NewbieRewardMask);

        rec.Calls.Clear();
        Assert.Null(kit.World.NpcScriptBypass(session, 31760, NewbieCouponCatalog.ScriptId, "newbie_give_coupon"));
        Assert.Contains("already", LastPage(rec), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, player.Inventory.CountOf(7832));
    }

    [Fact]
    public async Task Traveler_coupon_requires_first_class_transfer()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var rec = kit.Record();
        var (session, player) = await kit.EnterAsync(classId: 0);
        player.Level = 20;
        Assert.Null(kit.World.NpcScriptBypass(session, 31760, NewbieCouponCatalog.ScriptId, "traveller_give_coupon"));
        Assert.Contains("not eligible", LastPage(rec), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, player.Inventory!.CountOf(7833));

        player.ClassId = 1;
        rec.Calls.Clear();
        Assert.Null(kit.World.NpcScriptBypass(session, 31760, NewbieCouponCatalog.ScriptId, "traveller_give_coupon"));
        Assert.Contains("Traveler", LastPage(rec), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, player.Inventory.CountOf(7833));
        Assert.Equal(NewbieCouponCatalog.TravelerCouponBit, player.NewbieRewardMask);
    }
}