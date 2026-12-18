using Fineage.Protocol;
using Fineage.Net.Contract;
using Fineage.Zone.Net;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class NpcScriptAreaBypassTests
{
    static string LastPage(NetBridgeRecorder rec) => Assert.IsType<NpcHtmlMsg>(rec.LastHtml()).Html;

    [Fact]
    public async Task ToIVortex_green_trade_without_adena_shows_no_adena_page()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var rec = kit.Record();
        var (session, _) = await kit.EnterAsync();
        Assert.Null(kit.World.NpcScriptBypassForTest(session, 30949, "ToIVortex", "GREEN"));
        Assert.Contains("nothing", LastPage(rec), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EchoCrystals_empty_event_opens_theme_menu()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var rec = kit.Record();
        var (session, _) = await kit.EnterAsync();
        Assert.Null(kit.World.NpcScriptBypassForTest(session, 31042, "EchoCrystals", ""));
        Assert.Contains("4410", LastPage(rec), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ValakasTeleporters_open_door_does_not_show_unavailable()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var rec = kit.Record();
        var (session, _) = await kit.EnterAsync();
        Assert.Null(kit.World.NpcScriptBypassForTest(session, 31384, "ValakasTeleporters", "OPEN_DOOR_1"));
        Assert.DoesNotContain("not implemented", rec.LastHtml()?.Html ?? "", StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PaganTeleporters_mirror_teleports_player()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, _) = await kit.EnterAsync();
        int beforeX = session.X;
        Assert.Null(kit.World.NpcScriptBypassForTest(session, 32039, "PaganTeleporters", ""));
        Assert.NotEqual(beforeX, session.X);
    }

    [Fact]
    public async Task Baium_enter_without_fabric_shows_requirement_page()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var rec = kit.Record();
        var (session, _) = await kit.EnterAsync();
        Assert.Null(kit.World.NpcScriptBypassForTest(session, 31862, "Baium", "ENTER"));
        Assert.Contains("special object", LastPage(rec), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Frintezza_empty_event_requires_command_channel_leader()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var rec = kit.Record();
        var (session, _) = await kit.EnterAsync();
        Assert.Null(kit.World.NpcScriptBypassForTest(session, 32011, "Frintezza", ""));
        Assert.Contains("Command Channel Leader", LastPage(rec), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Unknown_script_still_logs_once_and_refuses()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var rec = kit.Record();
        var (session, _) = await kit.EnterAsync();
        Assert.Null(kit.World.NpcScriptBypassForTest(session, 30006, "TotallyUnknownScript", "x"));
        Assert.Contains("not implemented", LastPage(rec), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, kit.World.UnknownNpcScriptLogCount);
    }
}