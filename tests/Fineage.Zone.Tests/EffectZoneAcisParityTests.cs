using System.Text.Json;
using Fineage.Zone.Geo.ZoneTypes;
using Fineage.Zone.Spawns;
using Fineage.Zone.Tests.Support;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>Pinned aCis <c>EffectZone.java</c> runtime (#1606 PR B).</summary>
public sealed class EffectZoneAcisParityTests
{
    const int ZoneX0 = 45_000, ZoneY0 = 40_000, ZoneZ = -3_200;
    const int ZoneX1 = 47_000, ZoneY1 = 42_000;
    const int TraderObjectId = 9_001;

    sealed class FixedChanceRandom(int roll) : Random
    {
        public override int Next(int maxValue) => Math.Clamp(roll, 0, Math.Max(0, maxValue - 1));
    }

    static int ZoneCenterX => (ZoneX0 + ZoneX1) / 2;
    static int ZoneCenterY => (ZoneY0 + ZoneY1) / 2;

    static string EffectJson(
        string name,
        string skills = "1204-1;",
        int chance = 100,
        int initialMs = 1000,
        int reuseMs = 6000,
        string? target = null,
        bool bypass = true)
    {
        string targetExtras = target != null ? $",\"targetType\":\"{target}\"" : "";
        string bypassPart = bypass ? ",\"bypassSkillConditions\":\"true\"" : "";
        return "{\"type\":\"EffectZone\",\"name\":\"" + name + "\",\"shape\":\"Cuboid\",\"minZ\":-4000,\"maxZ\":-3000,"
            + "\"nodes\":[["
            + ZoneX0 + "," + ZoneY0 + "],[" + ZoneX1 + "," + ZoneY1 + "]],"
            + "\"stats\":{\"skillIdLvl\":\"" + skills + "\",\"chance\":\"" + chance + "\",\"initialDelay\":\""
            + initialMs + "\",\"reuse\":\"" + reuseMs + "\"" + bypassPart + targetExtras + "}}";
    }

    static NetTestKit Kit(Random? serviceRandom = null, ZoneTypeRegistry? rules = null, SpawnCatalog? spawns = null,
        string? map = null)
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, spawns: spawns, map: map,
            serviceRandom: serviceRandom ?? new FixedChanceRandom(0),
            combatRandom: new AlwaysLandCombatRandom());
        kit.World.ZoneRules = rules ?? ZoneTypeRegistry.Parse($$"""{"zones":[{{EffectJson("fx")}}]}""");
        return kit;
    }

    [Fact]
    public async Task First_pulse_after_initialDelay_then_every_reuse()
    {
        using var kit = Kit();
        var (session, player) = await kit.EnterAsync();
        kit.World.TeleportPlayer(session, ZoneCenterX, ZoneCenterY, ZoneZ);
        long t0 = kit.Now.ToUnixTimeMilliseconds();
        kit.World.AdvanceRuleZones(t0 + 999);
        Assert.DoesNotContain(player.Abnormals, a => a.Id == 1204);
        kit.World.AdvanceRuleZones(t0 + 1000);
        Assert.Contains(player.Abnormals, a => a.Id == 1204);
        kit.World.AdvanceRuleZones(t0 + 6999);
        Assert.Equal(1, player.Abnormals.Count(a => a.Id == 1204));
        kit.World.AdvanceRuleZones(t0 + 7000);
        Assert.Equal(1, player.Abnormals.Count(a => a.Id == 1204));
    }

    [Fact]
    public async Task Later_entrant_shares_zone_timer()
    {
        using var kit = Kit(rules: ZoneTypeRegistry.Parse($$"""{"zones":[{{EffectJson("fx")}}]}"""));
        var (s1, p1) = await kit.EnterAsync();
        kit.World.TeleportPlayer(s1, ZoneCenterX, ZoneCenterY, ZoneZ);
        long t0 = kit.Now.ToUnixTimeMilliseconds();
        kit.World.AdvanceRuleZones(t0 + 500);
        var (s2, p2) = await kit.EnterAsync(x: ZoneCenterX + 10);
        kit.World.TeleportPlayer(s2, ZoneCenterX + 10, ZoneCenterY, ZoneZ);
        kit.World.AdvanceRuleZones(t0 + 999);
        Assert.DoesNotContain(p1.Abnormals, a => a.Id == 1204);
        Assert.DoesNotContain(p2.Abnormals, a => a.Id == 1204);
        kit.World.AdvanceRuleZones(t0 + 1000);
        Assert.Contains(p1.Abnormals, a => a.Id == 1204);
        Assert.Contains(p2.Abnormals, a => a.Id == 1204);
    }

    [Fact]
    public async Task Leave_before_first_pulse_rearms_initialDelay()
    {
        using var kit = Kit();
        var (session, player) = await kit.EnterAsync();
        kit.World.TeleportPlayer(session, ZoneCenterX, ZoneCenterY, ZoneZ);
        long t0 = kit.Now.ToUnixTimeMilliseconds();
        kit.World.AdvanceRuleZones(t0 + 500);
        kit.World.TeleportPlayer(session, 0, 0, ZoneZ);
        kit.World.AdvanceRuleZones(t0 + 2000);
        Assert.DoesNotContain(player.Abnormals, a => a.Id == 1204);
        kit.World.TeleportPlayer(session, ZoneCenterX, ZoneCenterY, ZoneZ);
        long tReenter = t0 + 2000;
        kit.World.AdvanceRuleZones(tReenter + 999);
        Assert.DoesNotContain(player.Abnormals, a => a.Id == 1204);
        kit.World.AdvanceRuleZones(tReenter + 1000);
        Assert.Contains(player.Abnormals, a => a.Id == 1204);
    }

    [Fact]
    public async Task Chance_70_roll_69_applies_roll_70_skips()
    {
        using var kit = Kit(new FixedChanceRandom(69),
            ZoneTypeRegistry.Parse($$"""{"zones":[{{EffectJson("fx", chance: 70)}}]}"""));
        var (session, player) = await kit.EnterAsync();
        kit.World.TeleportPlayer(session, ZoneCenterX, ZoneCenterY, ZoneZ);
        long t0 = kit.Now.ToUnixTimeMilliseconds();
        kit.World.AdvanceRuleZones(t0 + 1000);
        Assert.Contains(player.Abnormals, a => a.Id == 1204);

        using var kitSkip = Kit(new FixedChanceRandom(70),
            ZoneTypeRegistry.Parse($$"""{"zones":[{{EffectJson("fx2", chance: 70)}}]}"""));
        var (s2, p2) = await kitSkip.EnterAsync();
        kitSkip.World.TeleportPlayer(s2, ZoneCenterX, ZoneCenterY, ZoneZ);
        long t1 = kitSkip.Now.ToUnixTimeMilliseconds();
        kitSkip.World.AdvanceRuleZones(t1 + 1000);
        Assert.DoesNotContain(p2.Abnormals, a => a.Id == 1204);
    }

    [Fact]
    public async Task Active_skill_skipped_other_skill_still_applies()
    {
        using var kit = Kit(serviceRandom: new FixedChanceRandom(0),
            rules: ZoneTypeRegistry.Parse($$"""{"zones":[{{EffectJson("fx", skills: "4148-7;4146-3;", bypass: false)}}]}"""));
        var (session, player) = await kit.EnterAsync(level: 40);
        kit.World.TeleportPlayer(session, ZoneCenterX, ZoneCenterY, ZoneZ);
        long t0 = kit.Now.ToUnixTimeMilliseconds();
        player.Abnormals.Add(new Fineage.Zone.Combat.ZoneAbnormalEntry
        {
            Id = 4148,
            SkillLevel = 7,
            Value = 8,
            ExpiresAtUnixMs = t0 + 60_000,
        });
        kit.World.AdvanceRuleZones(t0 + 1000);
        Assert.Equal(1, player.Abnormals.Count(a => a.Id == 4148));
        Assert.Contains(player.Abnormals, a => a.Id == 4146);
    }

    [Fact]
    public async Task Playable_servitor_inside_zone_without_owner_receives_effect()
    {
        const int WolfCollar = 2375;
        using var kit = Kit();
        var (session, player) = await kit.EnterAsync(classId: 0, level: 20);
        player.Inventory?.AddRestored(99, WolfCollar, 1, 0);
        int collarId = player.Inventory!.Items.Single(i => i.ItemId == WolfCollar).ObjectId;
        player.CastingUntilMs = 0;
        Assert.Null(await kit.World.TryUseItemAsync(session, collarId, CancellationToken.None));
        kit.World.ResolvePendingHitNow(player);
        var wolf = kit.World.SummonOfOnStep(player);
        Assert.NotNull(wolf);
        kit.World.TeleportPlayer(session, 0, 0, ZoneZ);
        wolf!.X = ZoneCenterX;
        wolf.Y = ZoneCenterY;
        wolf.Z = ZoneZ;
        kit.World.UpdateEffectZoneMembership(wolf);
        long t0 = kit.Now.ToUnixTimeMilliseconds();
        kit.World.AdvanceRuleZones(t0 + 1000);
        Assert.Contains(wolf.Abnormals, a => a.Id == 1204);
    }

    [Fact]
    public async Task Dead_player_skipped_on_pulse()
    {
        using var kit = Kit();
        var (session, player) = await kit.EnterAsync();
        kit.World.TeleportPlayer(session, ZoneCenterX, ZoneCenterY, ZoneZ);
        player.CurHp = 0;
        player.Dead = true;
        kit.World.AdvanceRuleZones(kit.Now.ToUnixTimeMilliseconds() + 10_000);
        Assert.DoesNotContain(player.Abnormals, a => a.Id == 1204);
    }

    [Fact]
    public async Task Npc_target_includes_non_attackable_npc()
    {
        var rules = ZoneTypeRegistry.Parse($$"""{"zones":[{{EffectJson("npcfx", target: "Npc")}}]}""");
        var map = SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["test"] = new("test", true,
            [
                new SpawnNpcDefinition(TraderObjectId, 30001, "Trader", ZoneCenterX, ZoneCenterY, ZoneZ, 0, false, 100,
                    80f, 40f, 60, 0),
            ]),
        });
        using var kit = Kit(rules: rules, spawns: map, map: "test");
        Assert.True(kit.World.TryGetEntityById(TraderObjectId, out var npc));
        kit.World.UpdateEffectZoneMembership(npc);
        kit.World.AdvanceRuleZones(kit.Now.ToUnixTimeMilliseconds() + 1000);
        Assert.Contains(npc.Abnormals, a => a.Id == 1204);
    }

    [Fact]
    public void Unknown_targetType_disables_zone_row()
    {
        var rules = ZoneTypeRegistry.Parse($$"""{"zones":[{{EffectJson("bad", target: "Pc")}}]}""");
        var pulse = rules.Profile<EffectZoneProfile>().Zones.Single(z => z.ZoneName == "bad");
        Assert.True(pulse.Disabled);
    }

    [Fact]
    public async Task Existing_wind_effect_zone_still_applies()
    {
        using var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, combatRandom: new AlwaysLandCombatRandom());
        var (session, player) = await kit.EnterAsync();
        kit.World.ZoneRules = ZoneTypeRegistry.Parse("""
            {"zones":[{"type":"EffectZone","name":"wind","shape":"Cuboid","minZ":-4000,"maxZ":-3000,
             "nodes":[[45000,40000],[47000,42000]],
             "stats":{"skillIdLvl":"1204-1;","initialDelay":"0","bypassSkillConditions":"true","removeEffectsOnExit":"true"}}]}
            """);
        kit.World.TeleportPlayer(session, ZoneCenterX, ZoneCenterY, ZoneZ);
        kit.World.AdvanceRuleZones(kit.Now.ToUnixTimeMilliseconds());
        Assert.Contains(player.Abnormals, a => a.Id == 1204);
    }

    [Fact]
    public void Godad_swamp_pc_skill_tokens_resolve_in_production_catalog()
    {
        string root = RepoRoot();
        string path = Path.Combine(root, "data", "zone-types.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var skills = TestCatalogs.Game.Skills;
        foreach (var z in doc.RootElement.GetProperty("zones").EnumerateArray())
        {
            if (z.GetProperty("type").GetString() != "EffectZone")
                continue;
            string name = z.GetProperty("name").GetString() ?? "";
            if (!name.StartsWith("godad_swamp_pc", StringComparison.Ordinal))
                continue;
            if (z.GetProperty("stats").TryGetProperty("default_enabled", out var en)
                && en.GetString()?.Equals("false", StringComparison.OrdinalIgnoreCase) == true)
                continue;
            string raw = z.GetProperty("stats").GetProperty("skillIdLvl").GetString() ?? "";
            foreach (var token in raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var parts = token.Split('-');
                int id = int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture);
                int level = int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture);
                var template = skills.Find(id);
                Assert.NotNull(template);
                Assert.True(template!.TryLevelData(level, out _), $"godad_swamp_pc skill {token}");
            }
        }
    }

    static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "scripts", "run-local-net.sh")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }
}