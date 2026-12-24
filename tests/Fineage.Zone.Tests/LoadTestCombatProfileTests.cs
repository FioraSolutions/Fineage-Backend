using Fineage.Zone;
using Fineage.Zone.Combat;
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
    /// <summary>Mobius CT0 <c>affectRange</c> for Whirlwind (36) and Thunder Storm (48); not the old 200 default.</summary>
    const int WarlordAoeAffectRange = 150;
    const int WarlordCastRange = 40;

    static int TotalHpWithinAffect(ZoneWorld world, ZoneEntity player, int range) =>
        world.RunOnWorldThread(() => world.SpawnedNpcs()
            .Where(n => n.Attackable && n.CurHp > 0 &&
                        ZoneCombat.InCastRange(player.X, player.Y, n.X, n.Y, range))
            .Sum(n => n.CurHp));

    static ZoneEntity? FocusMobInCastRange(ZoneWorld world, ZoneEntity player) =>
        world.RunOnWorldThread(() => world.SpawnedNpcs()
            .FirstOrDefault(n => n.Attackable && n.CurHp > 0 &&
                                 ZoneCombat.InCastRange(player.X, player.Y, n.X, n.Y, WarlordCastRange)));

    /// <summary>Corpse decay and respawn run on the slow spawn stage; tests advance them via <see cref="ZoneWorld.AdvanceSpawnSystem"/>.</summary>
    static void RepopulateCenterPack(NetTestKit kit)
    {
        kit.Now = kit.Now.AddMilliseconds(ZoneCombat.CorpseDecayMs + 500);
        kit.World.RunOnWorldThread(() => { kit.World.AdvanceSpawnSystem(); return 0; });
        kit.Now = kit.Now.AddSeconds(9);
        kit.World.RunOnWorldThread(() => { kit.World.AdvanceSpawnSystem(); return 0; });
    }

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

        for (int i = 0; i < LoadTestCombatSettings.RequiredSkillIds.Count; i++)
        {
            int skill = LoadTestCombatSettings.RequiredSkillIds[i];
            if (i > 0)
                RepopulateCenterPack(kit);

            // Each skill resolves its pending hit before the next cast (was: the next UseSkill replaced PendingHit).
            // AURA damage is centered on the caster with Mobius affectRange 150: the center-train pack out to ~140 uu
            // is hit; the selected target is only for cast animation when inside castRange (40).
            int packHpBefore = TotalHpWithinAffect(kit.World, player, WarlordAoeAffectRange);
            Assert.True(packHpBefore > 0, $"no living mobs within affectRange {WarlordAoeAffectRange} before skill {skill}");
            var focus = FocusMobInCastRange(kit.World, player);
            int targetId = focus?.ObjectId ?? 0;
            session.SelectedTargetId = targetId;
            Assert.Null(await kit.World.TrySkillUseAsync(session, skill, targetId, CancellationToken.None, ctrlPressed: false));
            kit.Now = kit.Now.AddSeconds(30);
            kit.World.ResolvePendingHitNow(player);
            int packHpAfter = TotalHpWithinAffect(kit.World, player, WarlordAoeAffectRange);
            Assert.True(packHpAfter < packHpBefore,
                $"skill {skill} did not reduce HP within affectRange {WarlordAoeAffectRange} ({packHpBefore} -> {packHpAfter})");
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
    public void FromEnvironment_leaves_prefix_null_when_unset()
    {
        using var _ = LoadTestEnvScope.Clear(
            LoadTestCombatSettings.EnvVar,
            LoadTestCombatSettings.TeleportEnvVar,
            LoadTestCombatSettings.AccountPrefixVar);
        LoadTestCombatSettings settings = LoadTestCombatSettings.FromEnvironment();
        Assert.Null(settings.AccountPrefix);
        Assert.False(settings.Enabled);
        Assert.False(settings.RequiresHighTcpConnectionFanout);
    }

    [Fact]
    public void FromEnvironment_preserves_prefix_with_combat_profile_disabled()
    {
        using var prefix = LoadTestEnvScope.Set(LoadTestCombatSettings.AccountPrefixVar, "loadbot");
        using var combat = LoadTestEnvScope.Clear(LoadTestCombatSettings.EnvVar);
        LoadTestCombatSettings settings = LoadTestCombatSettings.FromEnvironment();
        Assert.Equal("loadbot", settings.AccountPrefix);
        Assert.False(settings.Enabled);
        Assert.True(settings.RequiresHighTcpConnectionFanout);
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

file static class LoadTestEnvScope
{
    public static IDisposable Set(string name, string value)
    {
        string? previous = Environment.GetEnvironmentVariable(name);
        Environment.SetEnvironmentVariable(name, value);
        return new Reset(name, previous);
    }

    public static IDisposable Clear(params string[] names)
    {
        var previous = names.Select(n => (n, Environment.GetEnvironmentVariable(n))).ToArray();
        foreach (string name in names)
            Environment.SetEnvironmentVariable(name, null);
        return new ResetMany(previous);
    }

    sealed class Reset(string name, string? previous) : IDisposable
    {
        public void Dispose() => Environment.SetEnvironmentVariable(name, previous);
    }

    sealed class ResetMany((string Name, string? Previous)[] previous) : IDisposable
    {
        public void Dispose()
        {
            foreach ((string name, string? value) in previous)
                Environment.SetEnvironmentVariable(name, value);
        }
    }
}
