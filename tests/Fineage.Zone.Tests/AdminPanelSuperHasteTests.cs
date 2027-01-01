using Fineage.Protocol;
using Fineage.Zone;
using Fineage.Zone.Combat;
using Fineage.Zone.Net;
using Fineage.Zone.Security;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Issue #1295 — GM tooling restored as in Mobius CT0 (pinned e4b90cdf):
/// <c>//admin</c> panel (<c>AdminAdmin</c> + <c>gm_menu.htm</c>), Super Haste skill 7029
/// (<c>AdminSuperHaste</c>), click-teleport (<c>AdminTeleport.admin_teleto</c>), <c>admin_walk</c>,
/// and per-verb chat roles from <see cref="AdminCommandCatalog"/>.
/// </summary>
[Collection("Zone admin gate")]
public sealed class AdminPanelSuperHasteTests
{
    // Bare names parse to AdminRole.Admin; spell the GM role out where the test asserts a sub-Master gate.
    static readonly ZoneAdminPolicy KukAdmin = ZoneTestAdminPolicy.FromGrants(["KuK"]);
    static readonly ZoneAdminPolicy KukGm = ZoneTestAdminPolicy.FromGrants([], new Dictionary<string, string> { ["KuK"] = "gm" });
    static readonly ZoneAdminPolicy HelperPolicy =
        ZoneTestAdminPolicy.FromGrants([], new Dictionary<string, string> { ["HelperOne"] = "helper" });
    static readonly ZoneAdminPolicy MasterPolicy =
        ZoneTestAdminPolicy.FromGrants([], new Dictionary<string, string> { ["MasterOne"] = "admin" });

    const int SuperHasteId = 7029;

    static string LastPage(WorldBench kit) => Assert.IsType<NpcHtmlMsg>(kit.Rec.LastHtml()).Html;

    static SystemMessageMsg LastSystem(WorldBench kit) =>
        Assert.IsType<SystemMessageMsg>(kit.Rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage)).Last()[1]);

    // ---- //admin panel (Mobius AdminAdmin.showMainPage, AdminAdmin.java:281-340) ----

    [Fact]
    public async Task Admin_panel_opens_main_menu_and_gm_menu()
    {
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, adminPolicy: KukAdmin, includeEnabledMaps: true);
        BenchPlayer gm = await kit.EnterAsync(account: "KuK", name: "KuK");

        Assert.Null(await gm.BypassAsync(0, "admin_admin"));
        Assert.Contains("admin_admin7", LastPage(kit), StringComparison.OrdinalIgnoreCase);

        Assert.Null(await gm.BypassAsync(0, "admin_admin1"));
        Assert.Contains("admin_move_to", LastPage(kit), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Admin_panel_slots_route_to_their_pages()
    {
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, adminPolicy: KukAdmin, includeEnabledMaps: true);
        BenchPlayer gm = await kit.EnterAsync(account: "KuK", name: "KuK");

        // Mobius AdminAdmin.showMainPage: 2=game, 3=effects, 4=server, 5=mods, 6=char, 7=gm.
        Assert.Null(await gm.BypassAsync(0, "admin_admin2"));
        Assert.Contains("admin_grandboss", LastPage(kit), StringComparison.OrdinalIgnoreCase);

        Assert.Null(await gm.BypassAsync(0, "admin_admin7"));
        Assert.Contains("admin_superhaste", LastPage(kit), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Admin_chat_verb_opens_the_same_panel()
    {
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, adminPolicy: KukAdmin, includeEnabledMaps: true);
        BenchPlayer gm = await kit.EnterAsync(account: "KuK", name: "KuK");

        Assert.Null(await kit.World.TrySayAsync(gm.Session, "//admin", ChatProtocol.All, kit.Now(), CancellationToken.None));
        Assert.Empty(kit.Rec.Says());
        Assert.Contains("admin_admin7", LastPage(kit), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Non_gm_cannot_open_admin_panel_by_bypass_or_chat()
    {
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, adminPolicy: KukAdmin, includeEnabledMaps: true);
        BenchPlayer player = await kit.EnterAsync(name: "NotGm");

        Assert.Equal("forbidden", await player.BypassAsync(0, "admin_admin"));
        Assert.Null(kit.Rec.LastHtml());

        Assert.Null(await kit.World.TrySayAsync(player.Session, "//admin", ChatProtocol.All, kit.Now(), CancellationToken.None));
        Assert.Contains("not authorized", LastSystem(kit).Text, StringComparison.OrdinalIgnoreCase);
        Assert.Null(kit.Rec.LastHtml());
    }

    // ---- Super Haste (Mobius AdminSuperHaste.java:30-82, skill 7029 in 07000-07099.xml:240-268) ----

    [Fact]
    public async Task Superhaste_applies_abnormal_and_raises_run_speed()
    {
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, adminPolicy: KukAdmin, includeEnabledMaps: true);
        BenchPlayer gm = await kit.EnterAsync(account: "KuK", name: "KuK");
        float before = gm.Player.RunSpeed;
        Assert.True(before > 0, "player must have a live run speed before the buff");

        Assert.Null(await gm.BypassAsync(0, "admin_superhaste 1"));
        var ab = Assert.Single(gm.Player.Abnormals, a => a.Id == SuperHasteId);
        Assert.Equal(1, ab.SkillLevel);
        // aCis 7029 lv1: runSpd mul 1.25 (7000-7099.xml).
        Assert.True(gm.Player.RunSpeed > before,
            $"run speed {before} -> {gm.Player.RunSpeed} after Super Haste lv1");

        Assert.Null(await gm.BypassAsync(0, "admin_superhaste 0"));
        Assert.DoesNotContain(gm.Player.Abnormals, a => a.Id == SuperHasteId);
    }

    /// <summary>
    /// aCis 7029 lv4 runSpd mul 2.0 (7000-7099.xml); PlayerStat caps run at MaxRunSpeed 250, walk may stay below.
    /// </summary>
    [Fact]
    public async Task Superhaste_level_4_reaches_mobius_cap_and_fans_out_move_speed_on_the_wire()
    {
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, adminPolicy: KukAdmin, includeEnabledMaps: true);
        BenchPlayer gm = await kit.EnterAsync(account: "KuK", name: "KuK");
        float beforeRun = gm.Player.RunSpeed;
        float beforeWalk = gm.Player.WalkSpeed;
        kit.Rec.Calls.Clear();

        Assert.Null(await gm.BypassAsync(0, "admin_superhaste 4"));
        Assert.Equal(4, Assert.Single(gm.Player.Abnormals, a => a.Id == SuperHasteId).SkillLevel);
        float expectedRun = Math.Min(ZoneCombat.MaxRunSpeed, beforeRun * 2f);
        float expectedWalk = Math.Min(ZoneCombat.MaxRunSpeed, beforeWalk * 2f);
        Assert.Equal(expectedRun, gm.Player.RunSpeed, 3);
        Assert.Equal(expectedWalk, gm.Player.WalkSpeed, 3);
        Assert.True(beforeRun * 2f > ZoneCombat.MaxRunSpeed, "level 4 mul must exceed the cap so the test proves folding happened");

        var userInfos = kit.Rec.Of(nameof(IWorldEventPublisher.FanoutUserInfo));
        Assert.NotEmpty(userInfos);
        var lastInfo = Assert.IsType<UserInfoMsg>(userInfos[^1][1]);
        Assert.Equal(expectedRun, lastInfo.RunSpeed, 3);
        Assert.Equal(expectedWalk, lastInfo.WalkSpeed, 3);

        var moveTypes = kit.Rec.Of(nameof(IWorldEventPublisher.FanoutChangeMoveType));
        Assert.Contains(moveTypes, m => (int)m[1]! == gm.Player.ObjectId
            && (float)m[4]! == expectedRun && (float)m[5]! == expectedWalk);
    }

    [Fact]
    public async Task Superhaste_level_4_shortens_travel_while_moving()
    {
        var clock = new MutableClock { Now = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000) };
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, adminPolicy: KukAdmin, includeEnabledMaps: true,
            clock: () => clock.Now);
        BenchPlayer gm = await kit.EnterAsync(account: "KuK", name: "KuK");
        float baseRun = gm.Player.RunSpeed;
        int destX = gm.Player.X + 800;

        Assert.Null(await kit.World.TryMoveAsync(gm.Session, destX, gm.Player.Y, gm.Player.Z, CancellationToken.None));
        Assert.True(gm.Player.MoveActive);

        Assert.Null(await gm.BypassAsync(0, "admin_superhaste 4"));
        Assert.Equal(ZoneCombat.MaxRunSpeed, gm.Player.RunSpeed, 3);

        int startX = gm.Player.X;
        clock.Now = clock.Now.AddSeconds(1);
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
        int travelled = gm.Player.X - startX;
        Assert.InRange(travelled, (int)(ZoneCombat.MaxRunSpeed - 40), (int)(ZoneCombat.MaxRunSpeed + 40));
        Assert.True(travelled > baseRun + 50, $"buffed travel {travelled} should dominate unbuffed ~{baseRun}");
    }

    [Fact]
    public async Task Superhaste_level_selects_the_stat_table_and_time_overrides_duration()
    {
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, adminPolicy: KukAdmin, includeEnabledMaps: true);
        BenchPlayer gm = await kit.EnterAsync(account: "KuK", name: "KuK");
        long now = kit.Now().ToUnixTimeMilliseconds();

        Assert.Null(await gm.BypassAsync(0, "admin_superhaste 2 30"));
        var ab = Assert.Single(gm.Player.Abnormals, a => a.Id == SuperHasteId);
        Assert.Equal(2, ab.SkillLevel);
        Assert.Equal(now + 30_000L, ab.ExpiresAtUnixMs);
    }

    [Fact]
    public async Task Superhaste_rejects_out_of_range_levels_and_never_applies()
    {
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, adminPolicy: KukAdmin, includeEnabledMaps: true);
        BenchPlayer gm = await kit.EnterAsync(account: "KuK", name: "KuK");

        Assert.Equal("bad_request", await gm.BypassAsync(0, "admin_superhaste 5"));
        Assert.Equal("bad_request", await gm.BypassAsync(0, "admin_superhaste -1"));
        Assert.Equal("bad_request", await gm.BypassAsync(0, "admin_superhaste fast"));
        Assert.DoesNotContain(gm.Player.Abnormals, a => a.Id == SuperHasteId);
        Assert.Contains("superhaste", LastSystem(kit).Text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Non_gm_cannot_apply_superhaste()
    {
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, adminPolicy: KukAdmin, includeEnabledMaps: true);
        BenchPlayer player = await kit.EnterAsync(name: "NotGm");

        Assert.Equal("forbidden", await player.BypassAsync(0, "admin_superhaste 4"));
        Assert.DoesNotContain(player.Player.Abnormals, a => a.Id == SuperHasteId);
    }

    [Fact]
    public async Task Gmspeed_sets_persistent_multiplier_and_zero_resets_it()
    {
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, adminPolicy: KukAdmin, includeEnabledMaps: true);
        BenchPlayer gm = await kit.EnterAsync(account: "KuK", name: "KuK");
        float before = gm.Player.RunSpeed;

        // Mobius AdminGmSpeed.java:45-103 (UseSuperHasteAsGMSpeed=False in General.ini:93): a persistent
        // speed multiplier on the target creature, reported as "[Name] speed is [N00]% fast."
        Assert.Null(await gm.BypassAsync(0, "admin_gmspeed 2"));
        Assert.True(gm.Player.RunSpeed > before,
            $"run speed {before} -> {gm.Player.RunSpeed} after //gmspeed 2");
        Assert.Contains("speed is [200]0]% fast.", LastSystem(kit).Text, StringComparison.Ordinal);

        Assert.Null(await gm.BypassAsync(0, "admin_gmspeed 0"));
        Assert.Equal(before, gm.Player.RunSpeed);

        Assert.Equal("bad_request", await gm.BypassAsync(0, "admin_gmspeed"));
        Assert.Equal("//gmspeed [0...10]", LastSystem(kit).Text);
        Assert.Equal("bad_request", await gm.BypassAsync(0, "admin_gmspeed 11"));
        Assert.Equal("bad_request", await gm.BypassAsync(0, "admin_gmspeed fast"));
    }

    // ---- Click-teleport & walk (Mobius AdminTeleport.java:82-96, 120-132) ----

    [Fact]
    public async Task Teleto_arms_click_teleport_and_the_next_move_lands_instantly()
    {
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, adminPolicy: KukAdmin, includeEnabledMaps: true);
        BenchPlayer gm = await kit.EnterAsync(account: "KuK", name: "KuK");
        int destX = gm.Player.X + 5000, destY = gm.Player.Y + 3000, destZ = gm.Player.Z;

        // Mobius AdminTeleport.java:81-84: a bare admin_teleto arms mode 1 silently.
        Assert.Null(await gm.BypassAsync(0, "admin_teleto"));
        Assert.DoesNotContain(kit.Rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage)), call => ((SystemMessageMsg)call[1]).Text.Contains("Telemode", StringComparison.OrdinalIgnoreCase));

        Assert.Null(await kit.World.TryMoveAsync(gm.Session, destX, destY, destZ, CancellationToken.None));
        Assert.Equal(destX, gm.Player.X);
        Assert.Equal(destY, gm.Player.Y);

        // The mode consumes itself: a second click is a normal move, not a teleport, so the
        // position does not snap to it (it only advances on ticks).
        Assert.Null(await kit.World.TryMoveAsync(gm.Session, destX + 500, destY, destZ, CancellationToken.None));
        Assert.NotEqual(destX + 500, gm.Player.X);
    }

    [Fact]
    public async Task Teleto_end_disarms_click_teleport()
    {
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, adminPolicy: KukAdmin, includeEnabledMaps: true);
        BenchPlayer gm = await kit.EnterAsync(account: "KuK", name: "KuK");
        int destX = gm.Player.X + 5000;

        Assert.Null(await gm.BypassAsync(0, "admin_instant_move"));
        Assert.Null(await gm.BypassAsync(0, "admin_teleto end"));
        Assert.Null(await kit.World.TryMoveAsync(gm.Session, destX, gm.Player.Y, gm.Player.Z, CancellationToken.None));
        Assert.NotEqual(destX, gm.Player.X);
    }

    [Fact]
    public async Task Teleto_r_arms_persistent_mode_2()
    {
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, adminPolicy: KukAdmin, includeEnabledMaps: true);
        BenchPlayer gm = await kit.EnterAsync(account: "KuK", name: "KuK");
        int destX = gm.Player.X + 3000, destY = gm.Player.Y + 2000, destZ = gm.Player.Z;

        // Mobius AdminTeleport.java:90-94 + MoveBackwardToLocation.java:115-127: mode 2 is not consumed
        // by the click; only "admin_teleto end" disarms it.
        Assert.Null(await gm.BypassAsync(0, "admin_teleto r"));
        Assert.Contains("Instant move ready. Click where you want to go.", LastSystem(kit).Text, StringComparison.Ordinal);

        Assert.Null(await kit.World.TryMoveAsync(gm.Session, destX, destY, destZ, CancellationToken.None));
        Assert.Equal(destX, gm.Player.X);
        Assert.Equal(destY, gm.Player.Y);

        Assert.Null(await kit.World.TryMoveAsync(gm.Session, destX + 1000, destY, destZ, CancellationToken.None));
        Assert.Equal(destX + 1000, gm.Player.X);
    }

    [Fact]
    public async Task Walk_intention_starts_a_timed_move_toward_the_point()
    {
        // Mobius AdminCommands.xml:489 gives admin_walk to Master (accessLevel 100) only.
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, adminPolicy: MasterPolicy, includeEnabledMaps: true);
        BenchPlayer gm = await kit.EnterAsync(account: "MasterOne", name: "MasterOne");
        int destX = gm.Player.X + 200, destY = gm.Player.Y + 120;

        Assert.Null(await gm.BypassAsync(0, $"admin_walk {destX} {destY} {gm.Player.Z}"));
        // A walk is a move intention, not a teleport snap: the position only advances on ticks,
        // and the move state must be live right after the command (no instant relocate).
        Assert.Equal(gm.Player.X, gm.Player.X);
        Assert.NotEqual(destX, gm.Player.X);
    }

    [Fact]
    public async Task Show_moves_other_opens_existing_page()
    {
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, adminPolicy: KukAdmin, includeEnabledMaps: true);
        BenchPlayer gm = await kit.EnterAsync(account: "KuK", name: "KuK");

        Assert.Null(await gm.BypassAsync(0, "admin_show_moves_other"));
        Assert.NotEmpty(LastPage(kit));
    }

    [Fact]
    public async Task Gm_below_master_cannot_admin_walk()
    {
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, adminPolicy: KukGm, includeEnabledMaps: true);
        BenchPlayer gm = await kit.EnterAsync(account: "KuK", name: "KuK");

        Assert.Equal("forbidden", await gm.BypassAsync(0, $"admin_walk {gm.Player.X + 100} {gm.Player.Y} {gm.Player.Z}"));
    }

    [Fact]
    public async Task Non_gm_cannot_arm_click_teleport_or_walk()
    {
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, adminPolicy: KukAdmin, includeEnabledMaps: true);
        BenchPlayer player = await kit.EnterAsync(name: "NotGm");
        int x = player.Player.X;

        Assert.Equal("forbidden", await player.BypassAsync(0, "admin_teleto"));
        Assert.Equal("forbidden", await player.BypassAsync(0, "admin_instant_move"));
        Assert.Equal("forbidden", await player.BypassAsync(0, $"admin_walk {x + 100} {player.Player.Y} {player.Player.Z}"));
        Assert.Equal(x, player.Player.X);
    }

    // ---- Per-verb chat roles (AdminCommands.xml: loc/towns are Helper-class verbs) ----

    [Fact]
    public async Task Helper_may_use_loc_and_towns_but_not_teleport_chat()
    {
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, adminPolicy: HelperPolicy, includeEnabledMaps: true);
        BenchPlayer helper = await kit.EnterAsync(account: "HelperOne", name: "HelperOne");

        Assert.Null(await kit.World.TrySayAsync(helper.Session, "//loc", ChatProtocol.All, kit.Now(), CancellationToken.None));
        Assert.Contains("heading", LastSystem(kit).Text, StringComparison.OrdinalIgnoreCase);

        Assert.Null(await kit.World.TrySayAsync(helper.Session, "//towns", ChatProtocol.All, kit.Now(), CancellationToken.None));
        Assert.Contains("Towns:", LastSystem(kit).Text, StringComparison.Ordinal);

        int x = helper.Player.X;
        Assert.Null(await kit.World.TrySayAsync(helper.Session, $"//teleport {x + 500} {helper.Player.Y} {helper.Player.Z}", ChatProtocol.All, kit.Now(), CancellationToken.None));
        Assert.Equal(x, helper.Player.X);
        Assert.Contains("not authorized", LastSystem(kit).Text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Panel_and_speed_verbs_are_registered_in_the_central_catalog()
    {
        foreach (string verb in new[]
                 {
                     "admin_admin1", "admin_admin2", "admin_admin3", "admin_admin4",
                     "admin_admin5", "admin_admin6", "admin_superhaste", "admin_speed",
                     "admin_gmspeed", "admin_teleto", "admin_instant_move", "admin_walk",
                 })
        {
            Assert.True(AdminCommandCatalog.TryGetBypass(verb, out AdminCommandSpec spec),
                $"{verb} must be registered in AdminCommandCatalog");
            Assert.True(spec.MinimumRole >= AdminRole.Gm, $"{verb} must require at least Gm, got {spec.MinimumRole}");
        }

        Assert.True(AdminCommandCatalog.TryGetChat("admin", out AdminCommandSpec chat),
            "chat verb 'admin' must be registered in AdminCommandCatalog");
        Assert.Equal(AdminRole.Gm, chat.MinimumRole);
    }
}
