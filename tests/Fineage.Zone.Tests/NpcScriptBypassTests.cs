using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Net;
using Fineage.Zone.NpcHtml;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class NpcScriptBypassTests
{
    /// <summary>The page the client was last sent: the fanned-out <c>NpcHtml</c> from the script's own sender.</summary>
    static string LastPage(NetBridgeRecorder rec) => Assert.IsType<NpcHtmlMsg>(rec.LastHtml()).Html;

    [Fact]
    public async Task Unknown_script_shows_unavailable_and_logs_once()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var rec = kit.Record();
        var (session, _) = await kit.EnterAsync();
        Assert.Null(kit.World.NpcScriptBypassForTest(session, 30154, "NotARealMobiusScript", ""));
        Assert.Contains("not implemented", LastPage(rec), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, kit.World.UnknownNpcScriptLogCount);
    }

    [Fact]
    public async Task RaidbossInfo_opens_info_page_for_adventurer_guild()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var rec = kit.Record();
        var (session, _) = await kit.EnterAsync();
        Assert.Null(kit.World.NpcScriptBypassForTest(session, 31775, "RaidbossInfo", ""));
        Assert.Contains("Raid Monster Information", LastPage(rec), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("level20.htm", LastPage(rec), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RaidbossInfo_level_page_lists_raids()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var rec = kit.Record();
        var (session, _) = await kit.EnterAsync();
        Assert.Null(kit.World.NpcScriptBypassForTest(session, 31776, "RaidbossInfo", "level20.htm"));
        Assert.Contains("25372", LastPage(rec), StringComparison.Ordinal);
        Assert.Contains("Greyclaw", LastPage(rec), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RaidbossInfo_boss_id_places_radar_marker()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var rec = kit.Record();
        var (session, _) = await kit.EnterAsync();

        Assert.Null(kit.World.NpcScriptBypassForTest(session, 31775, "RaidbossInfo", "25001"));

        var dir = Assert.IsType<QuestDirectionNetMsg>(
            rec.Of(nameof(IWorldEventPublisher.FanoutQuestDirection)).Last()[1]);
        Assert.True(dir.Show);
        Assert.NotEqual(0, dir.X);
        Assert.NotEqual(0, dir.Y);
    }

    [Fact]
    public async Task NpcLocationInfo_opens_guide_root_for_newbie_guide()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var rec = kit.Record();
        var (session, _) = await kit.EnterAsync();
        Assert.Null(kit.World.NpcScriptBypassForTest(session, 30598, "NpcLocationInfo", ""));
        Assert.Contains("NpcLocationInfo", LastPage(rec), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Teleporter", LastPage(rec), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task NpcLocationInfo_digit_event_places_radar_and_MoveToLoc()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var rec = kit.Record();
        var (session, _) = await kit.EnterAsync();

        Assert.Null(kit.World.NpcScriptBypassForTest(session, 30598, "NpcLocationInfo", "30006"));
        Assert.Contains("direction of the arrow", LastPage(rec), StringComparison.OrdinalIgnoreCase);

        var dir = Assert.IsType<QuestDirectionNetMsg>(
            rec.Of(nameof(IWorldEventPublisher.FanoutQuestDirection)).Last()[1]);
        Assert.True(dir.Show);
        Assert.NotEqual(0, dir.X);
        Assert.NotEqual(0, dir.Y);
    }

    [Fact]
    public async Task ShadowWeapons_without_coupon_shows_exchange_no()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var rec = kit.Record();
        var (session, _) = await kit.EnterAsync();
        Assert.Null(kit.World.NpcScriptBypassForTest(session, 30037, "ShadowWeapons", ""));
        Assert.Contains("exchange coupon", LastPage(rec), StringComparison.OrdinalIgnoreCase);
    }
}
