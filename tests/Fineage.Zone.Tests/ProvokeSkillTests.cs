using Fineage.Game.Services;
using Fineage.Game.Skills;
using Fineage.Zone.Combat;
using Fineage.Zone.Geo;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Mobius Provoke (286): A1 AURA around the Warlord with <c>TargetMe</c> and <c>affectRange</c> 500.
/// Classification is by effect name and template fields, not by skill id in zone code.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ProvokeSkillTests
{
    const int Provoke = 286;
    const int Warlord = 3;
    const int NearbyMobId = 9_402_861;
    const int FarMobId = 9_402_862;
    const int FolkNpcId = 9_402_863;

    static NetTestKit Kit()
    {
        var npcs = new List<SpawnNpcDefinition>
        {
            new(NearbyMobId, 90000 + 1801, "Gremlin",
                NetTestKit.ElfX + 80, NetTestKit.ElfY, NetTestKit.ElfZ, 0, true, 50_000, 1f, 1f, 60, 0, "",
                "Monster", Level: 20, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0,
                Lethalable: true),
            new(FarMobId, 90000 + 1802, "Gremlin Mate",
                NetTestKit.ElfX + 520, NetTestKit.ElfY, NetTestKit.ElfZ, 0, true, 50_000, 1f, 1f, 60, 0, "",
                "Monster", Level: 20, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0,
                Lethalable: true),
            new(FolkNpcId, 30001, "Lector",
                NetTestKit.ElfX + 60, NetTestKit.ElfY + 40, NetTestKit.ElfZ, 0, false, 10_000, 1f, 1f, 60, 0, "Trader",
                "Merchant", Level: 70, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0)
        };
        return new NetTestKit(
            LoadTestCombatSettings.Disabled,
            SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
            {
                ["provoke"] = new("provoke", true, npcs)
            }),
            "provoke",
            geo: GeoEngine.Empty);
    }

    static async Task<(NetTestKit Kit, ZoneSession Session, ZoneEntity Player, ZoneEntity Nearby, ZoneEntity Far, ZoneEntity Folk)>
        EnterAsync()
    {
        var kit = Kit();
        var (session, player) = await kit.EnterAsync(classId: Warlord, race: 0, level: 60);
        player.CurMp = player.MaxMp = 500;
        player.KnownSkills[Provoke] = 3;
        Assert.True(kit.World.TryGetEntityById(NearbyMobId, out var nearby));
        Assert.True(kit.World.TryGetEntityById(FarMobId, out var far));
        Assert.True(kit.World.TryGetEntityById(FolkNpcId, out var folk));
        nearby.MaxHp = nearby.CurHp = 50_000;
        far.MaxHp = far.CurHp = 50_000;
        return (kit, session, player, nearby, far, folk);
    }

    [Fact]
    public void Skill_catalog_has_Mobius_TargetMe_and_500_affect_range()
    {
        var effects = SkillEffectCatalog.LoadDefault();
        Assert.True(effects.TryGet(Provoke, out var rows));
        Assert.Contains(rows, e => e.Name == "TargetMe");
        Assert.DoesNotContain(rows, e => e.Name == "DefenceTrait");

        var template = SkillCatalog.Load(TeleportCatalog.FindFile(SkillCatalog.FileName)
            ?? throw new InvalidOperationException("skills.json")).Find(Provoke);
        Assert.NotNull(template);
        Assert.Equal(500, template!.AffectRange);
        Assert.Equal("AURA", template.TargetType, ignoreCase: true);
    }

    [Fact]
    public async Task Cast_with_no_target_selected_aggregates_idle_mobs_inside_radius()
    {
        var (kit, session, player, nearby, far, folk) = await EnterAsync();
        session.SelectedTargetId = 0;

        Assert.Null(await kit.World.TrySkillUseAsync(session, Provoke, targetObjectId: 0, CancellationToken.None));
        kit.World.ResolvePendingHitNow(player);

        Assert.True(nearby.HateList.ContainsKey(player.ObjectId));
        Assert.Equal(player.ObjectId, nearby.AggroTargetId);
        Assert.True(nearby.Running);
        Assert.False(far.HateList.ContainsKey(player.ObjectId));
        Assert.False(folk.HateList.ContainsKey(player.ObjectId));

        kit.Now = kit.Now.AddSeconds(3);
        await kit.World.RunCombatTickAsync(CancellationToken.None);
        Assert.True(nearby.Chasing || nearby.AggroTargetId == player.ObjectId);
    }

    [Fact]
    public async Task Cast_with_a_primary_target_still_hits_the_aura()
    {
        var (kit, session, player, nearby, far, _) = await EnterAsync();
        session.SelectedTargetId = nearby.ObjectId;

        Assert.Null(await kit.World.TrySkillUseAsync(session, Provoke, nearby.ObjectId, CancellationToken.None));
        kit.World.ResolvePendingHitNow(player);

        Assert.True(nearby.HateList.ContainsKey(player.ObjectId));
        Assert.Equal(player.ObjectId, nearby.AggroTargetId);
        Assert.False(far.HateList.ContainsKey(player.ObjectId));
    }

    [Fact]
    public async Task Mobs_outside_affect_range_are_untouched()
    {
        var (kit, session, player, _, far, _) = await EnterAsync();
        session.SelectedTargetId = 0;

        Assert.Null(await kit.World.TrySkillUseAsync(session, Provoke, 0, CancellationToken.None));
        kit.World.ResolvePendingHitNow(player);

        Assert.False(far.HateList.ContainsKey(player.ObjectId));
        Assert.Equal(0, far.AggroTargetId);
    }
}