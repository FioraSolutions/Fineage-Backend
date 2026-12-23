using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

[CollectionDefinition("Zone load-test gate", DisableParallelization = true)]
public sealed class ZoneLoadTestGateCollection;

/// <summary>
/// Perf #965: the load-test combat profile must build a Warlord that knows the scenario's pole AoE rotation, and the
/// load-test TeleportToLocation path must stay closed to every account outside the load-test prefix.
/// </summary>
[Collection("Zone load-test gate")]
public sealed class LoadTestCombatProfileTests
{
    const int ArenaX = -71100, ArenaY = 258400, ArenaZ = -3148;

    /// <summary>The arena map is disabled in the datapack (hosted worlds never spawn it); tests enable their copy.</summary>
    static NetTestKit Arena(LoadTestCombatSettings loadTestCombat)
    {
        var arena = Fineage.Zone.Spawns.SpawnCatalog.LoadDefault().Maps["loadtest_aoe_arena"];
        Assert.False(arena.Enabled);
        var catalog = Fineage.Zone.Spawns.SpawnCatalog.From(new Dictionary<string, Fineage.Zone.Spawns.SpawnMapDefinition>
        {
            [arena.MapId] = new(arena.MapId, true, arena.Npcs)
        });
        return new NetTestKit(loadTestCombat: loadTestCombat, catalog, arena.MapId);
    }

    [Fact]
    public async Task Profile_makes_a_warlord_that_casts_whirlwind_and_thunder_storm()
    {
        var kit = Arena(LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync(classId: 0, race: 0, level: 77, x: ArenaX, y: ArenaY, z: ArenaZ);
        kit.World.RunOnWorldThread(() => { kit.World.ApplyLoadTestCombatProfile(player); return 0; });

        Assert.Equal(LoadTestCombatSettings.WarlordClassId, player.ClassId);
        Assert.Equal(3, player.ClassId);
        Assert.Equal(LoadTestCombatSettings.CombatLevel, player.Level);
        Assert.True(player.Exp >= Fineage.Accounts.ClassTemplates.Catalog.Experience.ExpToBeLevel(LoadTestCombatSettings.CombatLevel));
        foreach (int skill in LoadTestCombatSettings.RequiredSkillIds)
            Assert.True(player.KnownSkills.ContainsKey(skill), $"warlord does not know skill {skill}");
        var spear = player.Inventory!.FindByItemId(LoadTestCombatSettings.PolearmItemId);
        Assert.NotNull(spear);
        Assert.True(spear!.IsEquipped);

        foreach (int skill in LoadTestCombatSettings.RequiredSkillIds)
        {
            // Each skill gets a living arena mob: the previous skill's hit really lands now (it used to be dropped
            // when the next UseSkill replaced the PendingHit), and it can kill its low-HP target.
            var mob = kit.World.FirstAttackableNpc()!;
            int hpBefore = mob.CurHp;
            session.SelectedTargetId = mob.ObjectId;
            Assert.Null(await kit.World.TrySkillUseAsync(session, skill, mob.ObjectId, CancellationToken.None, ctrlPressed: false));
            kit.Now = kit.Now.AddSeconds(30);
            kit.World.ResolvePendingHitNow(player);
            Assert.True(mob.CurHp < hpBefore, $"skill {skill} hit did not land on {mob.ObjectId} ({hpBefore} -> {mob.CurHp})");
        }
    }

    [Fact]
    public async Task Profile_reapplied_on_relog_keeps_one_spear()
    {
        var kit = Arena(LoadTestCombatSettings.Disabled);
        var (_, player) = await kit.EnterAsync(classId: 0, race: 0, level: 77, x: ArenaX, y: ArenaY, z: ArenaZ);
        kit.World.RunOnWorldThread(() => { kit.World.ApplyLoadTestCombatProfile(player); return 0; });
        kit.World.RunOnWorldThread(() => { kit.World.ApplyLoadTestCombatProfile(player); return 0; });

        Assert.Single(player.Inventory!.Items, i => i.ItemId == LoadTestCombatSettings.PolearmItemId);
    }

    [Fact]
    public void High_tcp_fanout_follows_account_prefix_or_combat_profile()
    {
        Assert.False(LoadTestCombatSettings.Disabled.RequiresHighTcpConnectionFanout);
        Assert.True(new LoadTestCombatSettings(enabled: false, teleportEnabled: false, accountPrefix: "loadbot")
            .RequiresHighTcpConnectionFanout);
        Assert.True(new LoadTestCombatSettings(enabled: true, teleportEnabled: false, accountPrefix: null)
            .RequiresHighTcpConnectionFanout);
    }

    [Fact]
    public async Task Teleport_is_unknown_opcode_unless_enabled_for_a_load_test_account()
    {
        // One world per gate shape, configured explicitly: the closed world refuses, the open world whose
        // prefix matches this account teleports — no process-global env vars for parallel worlds to inherit.
        var closed = Arena(LoadTestCombatSettings.Disabled);
        var (closedSession, _) = await closed.EnterAsync(classId: 0, race: 0, level: 77, x: ArenaX, y: ArenaY, z: ArenaZ);
        Assert.Equal("unknown_opcode", closed.World.RunOnWorldThread(() => closed.World.TryLoadTestTeleport(closedSession, ArenaX + 300, ArenaY, ArenaZ)));

        var open = Arena(loadTestCombat: new LoadTestCombatSettings(enabled: false, teleportEnabled: true, accountPrefix: "nobody-"));
        var (openSession, _) = await open.EnterAsync(classId: 0, race: 0, level: 77, x: ArenaX, y: ArenaY, z: ArenaZ);
        Assert.Equal("unknown_opcode", open.World.RunOnWorldThread(() => open.World.TryLoadTestTeleport(openSession, ArenaX + 300, ArenaY, ArenaZ)));

        var matching = Arena(loadTestCombat: new LoadTestCombatSettings(enabled: false, teleportEnabled: true, accountPrefix: "net"));
        var (session, player) = await matching.EnterAsync(classId: 0, race: 0, level: 77, x: ArenaX, y: ArenaY, z: ArenaZ);
        Assert.Null(matching.World.RunOnWorldThread(() => matching.World.TryLoadTestTeleport(session, ArenaX + 300, ArenaY, ArenaZ)));
        Assert.Equal(ArenaX + 300, player.X);
        Assert.Equal(ArenaY, player.Y);
    }
}
