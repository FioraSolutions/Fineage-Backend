using Fineage.Game.Services;
using Fineage.Game.Skills;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Mobius Provoke (286): A1 AURA with per-rank <c>affectRange</c> and negative <c>effectPoint</c> only — no
/// <c>&lt;for&gt;</c> block in CT0. Zone routes it through the effect-point area hate utility pipeline.
/// </summary>
public sealed class ProvokeSkillTests
{
    const int Provoke = 286;
    const int Warlord = 3;
    const int NearbyMobId = 9_402_861;
    const int MidMobId = 9_402_862;
    const int FarMobId = 9_402_863;
    const int OutMobId = 9_402_864;
    static NetTestKit Kit()
    {
        var npcs = new List<SpawnNpcDefinition>
        {
            new(NearbyMobId, 90000 + 1801, "Gremlin",
                NetTestKit.ElfX + 80, NetTestKit.ElfY, NetTestKit.ElfZ, 0, true, 50_000, 1f, 1f, 60, 0, "",
                "Monster", Level: 20, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0,
                Lethalable: true),
            new(MidMobId, 90000 + 1802, "Gremlin Mid",
                NetTestKit.ElfX + 600, NetTestKit.ElfY, NetTestKit.ElfZ, 0, true, 50_000, 1f, 1f, 60, 0, "",
                "Monster", Level: 20, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0,
                Lethalable: true),
            new(FarMobId, 90000 + 1803, "Gremlin Far",
                NetTestKit.ElfX + 850, NetTestKit.ElfY, NetTestKit.ElfZ, 0, true, 50_000, 1f, 1f, 60, 0, "",
                "Monster", Level: 20, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0,
                Lethalable: true),
            new(OutMobId, 90000 + 1804, "Gremlin Out",
                NetTestKit.ElfX + 950, NetTestKit.ElfY, NetTestKit.ElfZ, 0, true, 50_000, 1f, 1f, 60, 0, "",
                "Monster", Level: 20, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0,
                Lethalable: true)
        };
        return new NetTestKit(
            LoadTestCombatSettings.Disabled,
            SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
            {
                ["provoke"] = new("provoke", true, npcs)
            }),
            "provoke",
            geo: Fineage.Zone.Geo.GeoEngine.Empty);
    }

    static async Task<(NetTestKit Kit, ZoneSession Session, ZoneEntity Player)> EnterWarlordAsync(int provokeLevel = 3)
    {
        var kit = Kit();
        var (session, player) = await kit.EnterAsync(classId: Warlord, race: 0, level: 60);
        player.CurMp = player.MaxMp = 500;
        player.KnownSkills[Provoke] = provokeLevel;
        foreach (int id in new[] { NearbyMobId, MidMobId, FarMobId, OutMobId })
        {
            Assert.True(kit.World.TryGetEntityById(id, out var mob));
            mob!.MaxHp = mob.CurHp = 50_000;
        }
        return (kit, session, player);
    }

    static async Task ResolveProvokeHitAsync(NetTestKit kit, ZoneSession session, ZoneEntity player, int targetId = 0)
    {
        Assert.Null(await kit.World.TrySkillUseAsync(session, Provoke, targetId, CancellationToken.None));
        kit.Now = kit.Now.AddSeconds(2);
        kit.World.ResolvePendingHitNow(player);
    }

    [Fact]
    public void Skill_catalog_matches_Mobius_per_level_affect_range_and_has_no_fake_combat_effects_row()
    {
        var effects = SkillEffectCatalog.LoadDefault();
        Assert.False(effects.TryGet(Provoke, out _));

        var template = SkillCatalog.Load(TeleportCatalog.FindFile(SkillCatalog.FileName)
            ?? throw new InvalidOperationException("skills.json")).Find(Provoke);
        Assert.NotNull(template);
        Assert.Equal("AURA", template!.TargetType, ignoreCase: true);
        Assert.Equal([500, 700, 900], template.AffectRangeLevels);
        Assert.Equal(500, template.AffectRangeAt(1));
        Assert.Equal(700, template.AffectRangeAt(2));
        Assert.Equal(900, template.AffectRangeAt(3));
        Assert.True(template.EffectPointAt(1) < 0);
    }

    [Theory]
    [InlineData(1, new[] { NearbyMobId }, new[] { MidMobId, FarMobId, OutMobId })]
    [InlineData(2, new[] { NearbyMobId, MidMobId }, new[] { FarMobId, OutMobId })]
    [InlineData(3, new[] { NearbyMobId, MidMobId, FarMobId }, new[] { OutMobId })]
    public async Task Affect_radius_follows_skill_level(int level, int[] inside, int[] outside)
    {
        var (kit, _, player) = await EnterWarlordAsync(level);
        var ids = kit.World.HostileAffectTargetIds(player, null, Provoke);
        foreach (int id in inside)
            Assert.Contains(id, ids);
        foreach (int id in outside)
            Assert.DoesNotContain(id, ids);
    }

    [Fact]
    public async Task Hit_applies_effect_point_hate_and_mob_chases_after_combat_tick()
    {
        var kit = new NetTestKit(
            LoadTestCombatSettings.Disabled,
            SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
            {
                ["provoke-one"] = new("provoke-one", true,
                [
                    new SpawnNpcDefinition(NearbyMobId, 90000 + 1801, "Gremlin",
                        NetTestKit.ElfX + 100, NetTestKit.ElfY, NetTestKit.ElfZ, 0, true, 50_000, 1f, 1f, 60, 0, "",
                        "Monster", Level: 20, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0,
                        Lethalable: true)
                ])
            }),
            "provoke-one",
            geo: Fineage.Zone.Geo.GeoEngine.Empty);
        var (session, player) = await kit.EnterAsync(classId: Warlord, race: 0, level: 60);
        player.CurMp = player.MaxMp = 500;
        player.KnownSkills[Provoke] = 1;
        Assert.True(kit.World.TryGetEntityById(NearbyMobId, out var nearby));
        nearby!.MaxHp = nearby.CurHp = 50_000;
        Assert.False(nearby.Chasing);
        session.SelectedTargetId = 0;

        Assert.Null(await kit.World.TrySkillUseAsync(session, Provoke, 0, CancellationToken.None));
        kit.Now = kit.Now.AddSeconds(2);
        kit.World.ResolvePendingHitNow(player);

        Assert.True(nearby.HateList.ContainsKey(player.ObjectId));
        Assert.Equal(player.ObjectId, nearby.AggroTargetId);
        Assert.True(nearby.Running);
        Assert.False(nearby.Chasing);

        await kit.World.RunCombatTickAsync(CancellationToken.None);
        Assert.True(nearby.MoveActive, "provoked mob out of melee should chase");
    }

    [Fact]
    public async Task Players_in_a_peace_zone_are_not_forced_to_attack()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, SpawnCatalog.LoadDefault(), "elven_starting");
        var (warlordS, warlord) = await kit.EnterAsync(classId: 0, level: 60);
        warlord.CurMp = warlord.MaxMp = 500;
        warlord.KnownSkills[Provoke] = 3;

        var (_, peacePlayer) = await kit.EnterAsync(classId: 0);
        peacePlayer.PvpFlagged = true;
        Assert.True(kit.World.Peace.Contains(peacePlayer.X, peacePlayer.Y, peacePlayer.Z));

        Assert.Null(await kit.World.TrySkillUseAsync(warlordS, Provoke, 0, CancellationToken.None));
        kit.Now = kit.Now.AddSeconds(2);
        kit.World.ResolvePendingHitNow(warlord);

        Assert.Equal(0, peacePlayer.Intent.AutoAttackTargetId);
        Assert.NotEqual(warlord.ObjectId, peacePlayer.AggroTargetId);
        Assert.False(warlord.PvpFlagged);
    }

    [Theory]
    [InlineData(1344)]
    [InlineData(1345)]
    public async Task Mass_bane_auras_with_skill_combat_rows_cast_through_attack_path(int skillId)
    {
        var (kit, session, player) = await EnterWarlordAsync(1);
        Assert.True(kit.World.TryGetEntityById(NearbyMobId, out var mob));
        player.KnownSkills[skillId] = 1;
        player.CurMp = player.MaxMp = 500;
        session.SelectedTargetId = mob!.ObjectId;

        // aCis OP_ACTIVE WARRIOR_BANE / MAGE_BANE: real debuff skills, not effect-point-only hate utilities.
        var error = await kit.World.TrySkillUseAsync(session, skillId, mob.ObjectId, CancellationToken.None);
        Assert.Null(error);
        Assert.True(player.CastingUntilMs > 0 || player.PendingHit != null);
    }

    [Fact]
    public async Task Party_mate_and_flagged_enemy_players_are_not_provoked()
    {
        var kit = Kit();
        var (leaderS, leader) = await kit.EnterAsync(classId: Warlord, race: 0, level: 60);
        leader.CurMp = leader.MaxMp = 500;
        leader.KnownSkills[Provoke] = 3;
        var (mateS, mate) = await kit.EnterAsync(classId: 0, x: NetTestKit.ElfX + 40, y: NetTestKit.ElfY, z: NetTestKit.ElfZ);
        Assert.Null(await kit.World.TryPartyInviteAsync(leaderS, mate.ObjectId, 0, CancellationToken.None));
        Assert.Null(await kit.World.TryPartyAnswerAsync(mateS, leader.ObjectId, 1, CancellationToken.None));

        var (enemyS, enemy) = await kit.EnterAsync(classId: 0, x: NetTestKit.ElfX + 50, y: NetTestKit.ElfY + 10, z: NetTestKit.ElfZ);
        enemy.PvpFlagged = true;

        await ResolveProvokeHitAsync(kit, leaderS, leader);

        Assert.Equal(0, mate.Intent.AutoAttackTargetId);
        Assert.Equal(0, enemy.Intent.AutoAttackTargetId);
        Assert.NotEqual(leader.ObjectId, mate.AggroTargetId);
        Assert.NotEqual(leader.ObjectId, enemy.AggroTargetId);
    }
}