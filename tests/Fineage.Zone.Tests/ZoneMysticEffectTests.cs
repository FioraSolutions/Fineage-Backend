using Fineage.Game;
using Fineage.Game.Skills;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Geo;
using Fineage.Zone.Simulation;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Generic mystic-family handlers (DeathLink, ElementSeed conditions, Distrust, Confuse, CA1 channel, AURA mana burn).
/// Classification is by effect / condition name, never by skill id.
/// </summary>
public sealed class ZoneMysticEffectTests
{
    const int CurseDiscord = 1163;
    const int Madness = 1105;
    const int SeedOfFire = 1285;
    const int SeedOfWater = 1286;
    const int SeedOfWind = 1287;
    const int AuraSymphony = 1288;
    const int Inferno = 1289;
    const int Blizzard = 1290;
    const int DemonWind = 1291;
    const int ElementalAssault = 1292;
    const int ElementalSymphony = 1293;
    const int ElementalStorm = 1294;
    const int AquaSplash = 1295;
    const int ManaStorm = 1399;
    const int Volcano = 1419;
    const int SpellForce = 5105;
    const int MagicSymbol = 8876;
    const int BlockShield = 1358;
    const int GremlinNpcId = 20001;
    const int MobId = 9_401_901;
    const int MateId = 9_401_902;

    sealed class AlwaysRoll : Random
    {
        public override int Next(int maxValue) => 0;
        public override int Next(int minValue, int maxValue) => minValue;
        public override double NextDouble() => 0d;
    }

    static (NetTestKit Kit, NetBridgeRecorder Rec) Kit(bool twoMobs = true, GameData? game = null)
    {
        var npcs = new List<SpawnNpcDefinition>
        {
            new(MobId, GremlinNpcId, "Gremlin",
                NetTestKit.ElfX + 40, NetTestKit.ElfY, NetTestKit.ElfZ, 0, true, 50_000, 1f, 1f, 60, 0, "", "Monster",
                Level: 20, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0,
                ClanHelpRange: 400, Clans: ["ogre_clan"], Lethalable: true)
        };
        if (twoMobs)
        {
            npcs.Add(new(MateId, GremlinNpcId, "Gremlin Mate",
                NetTestKit.ElfX + 60, NetTestKit.ElfY, NetTestKit.ElfZ, 0, true, 50_000, 1f, 1f, 60, 0, "", "Monster",
                Level: 20, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0,
                ClanHelpRange: 400, Clans: ["ogre_clan"], Lethalable: true));
        }
        var kit = new NetTestKit(
        loadTestCombat: LoadTestCombatSettings.Disabled,
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["mystic"] = new("mystic", true, npcs)
        }),
        "mystic",
        geo: GeoEngine.Empty,
        combatRandom: new AlwaysRoll(),
        simulationSeed: 55,
        regionExecutor: SequentialRegionExecutor.Instance,
        game: game
);
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        return (kit, rec);
    }

    static async Task<(NetTestKit Kit, ZoneSession Session, ZoneEntity Player, ZoneEntity Mob, ZoneEntity? Mate)> EnterAsync(
        int classId = 10, int level = 80, bool twoMobs = true, GameData? game = null)
    {
        var (kit, _) = Kit(twoMobs, game);
        var (session, player) = await kit.EnterAsync(classId: classId, race: 0, level: level);
        player.CurMp = player.MaxMp = 4000;
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        kit.World.TryGetEntityById(MateId, out var mate);
        mob.CurMp = mob.MaxMp = 500;
        if (mate != null)
            mate.CurMp = mate.MaxMp = 500;
        return (kit, session, player, mob, mate);
    }

    /// <summary>aCis <c>EffectSeed</c> power (cast gates), distinct from Mobius element-window counters.</summary>
    static void SetAcisSeedPower(ZoneEntity player, string element, int power, long nowUnixMs)
    {
        int id = element.ToUpperInvariant() switch
        {
            "FIRE" => SeedOfFire,
            "WATER" => SeedOfWater,
            "WIND" => SeedOfWind,
            _ => throw new ArgumentOutOfRangeException(nameof(element), element, null)
        };
        for (int i = 0; i < player.Abnormals.Count; i++)
        {
            if (player.Abnormals[i].Id != id)
                continue;
            player.Abnormals[i].Value = power;
            player.Abnormals[i].ExpiresAtUnixMs = nowUnixMs + 60_000;
            return;
        }

        player.Abnormals.Add(new ZoneAbnormalEntry
        {
            Id = id,
            Value = power,
            SkillLevel = 1,
            ExpiresAtUnixMs = nowUnixMs + 60_000
        });
    }

    [Theory]
    [InlineData(100, 100, 0d)]
    [InlineData(50, 100, 1d)]
    [InlineData(0, 100, 2d)]
    [InlineData(25, 100, 1.5d)]
    public void DeathLink_scales_power_from_caster_hp_ratio(int cur, int max, double expect) =>
        Assert.Equal(expect, ZoneWorld.DeathLinkPowerMul(cur, max), precision: 5);

    [Fact]
    public async Task Symphony_refuses_without_element_seeds()
    {
        var (kit, session, player, mob, _) = await EnterAsync();
        player.KnownSkills[AuraSymphony] = 1;
        // Mobius checkCondition refuse (no element seeds): unsuitable terms + ActionFailed (coded here).
        Assert.Equal(SkillProtocol.UnsuitableTerms,
            await kit.World.TrySkillUseAsync(session, AuraSymphony, MobId, CancellationToken.None));
        Assert.False(player.SkillReuseUntilMs.ContainsKey(AuraSymphony));
        Assert.Equal(0, player.CastingUntilMs);
    }

    [Fact]
    public async Task Symphony_starts_when_any_two_element_seeds_are_present()
    {
        var (kit, session, player, mob, _) = await EnterAsync();
        player.KnownSkills[AuraSymphony] = 1;
        long now = kit.Now.ToUnixTimeMilliseconds();
        SetAcisSeedPower(player, "FIRE", 1, now);
        SetAcisSeedPower(player, "WATER", 1, now);
        Assert.Null(await kit.World.TrySkillUseAsync(session, AuraSymphony, MobId, CancellationToken.None));
        Assert.True(player.CastingUntilMs > 0 || player.SkillReuseUntilMs.ContainsKey(AuraSymphony));
    }

    [Fact]
    public async Task Aura_symphony_via_real_seed_skills_deals_damage_with_two_seeds()
    {
        var (kit, session, player, mob, _) = await EnterAsync();
        var (allySession, ally) = await kit.EnterAsync(classId: 10, race: 0, level: 80, x: player.X, y: player.Y, z: player.Z);
        player.KnownSkills[SeedOfWater] = 1;
        ally.KnownSkills[SeedOfFire] = 1;
        player.KnownSkills[AuraSymphony] = 1;
        ally.CurMp = ally.MaxMp = 4000;

        Assert.Null(await kit.World.TrySkillUseAsync(session, SeedOfWater, player.ObjectId, CancellationToken.None));
        kit.World.ResolvePendingHitNow(player);
        player.CastingUntilMs = 0;

        Assert.Null(await kit.World.TrySkillUseAsync(allySession, SeedOfFire, player.ObjectId, CancellationToken.None));
        kit.World.ResolvePendingHitNow(ally);
        ally.CastingUntilMs = 0;

        Assert.Equal(1, kit.World.ElementSeedCount(player, "WATER"));
        Assert.Equal(1, kit.World.ElementSeedCount(player, "FIRE"));

        int before = mob.CurHp;
        player.CastingUntilMs = 0;
        player.Intent.PendingCastSkillId = 0;
        Assert.Null(await kit.World.TrySkillUseAsync(session, AuraSymphony, MobId, CancellationToken.None));
        kit.World.ResolvePendingHitNow(player);
        Assert.True(mob.CurHp < before, "Aura Symphony must deal damage once two element seeds are present.");
    }

    static async Task CastSeedOnAsync(
        NetTestKit kit,
        ZoneSession casterSession,
        ZoneEntity caster,
        int seedSkillId,
        int targetObjectId)
    {
        caster.SkillReuseUntilMs.Remove(seedSkillId);
        caster.CastingUntilMs = 0;
        caster.Intent.PendingCastSkillId = 0;
        Assert.Null(await kit.World.TrySkillUseAsync(casterSession, seedSkillId, targetObjectId, CancellationToken.None));
        kit.World.ResolvePendingHitNow(caster);
        caster.CastingUntilMs = 0;
        caster.Intent.PendingCastSkillId = 0;
    }

    [Fact]
    public async Task Refused_seed_buff_still_adds_water_element_seed_on_real_cast()
    {
        var seedPdUp = CloneWithAbnormalType(TestCatalogs.Game.Skills.Require(SeedOfWater), "PD_UP");
        var game = GameData.From(
            TestCatalogs.Game.Items,
            TestCatalogs.Game.StarterKits,
            skills: SkillCatalog.WithOverrides(TestCatalogs.Game.Skills, seedPdUp));
        var (kit, session, player, _, _) = await EnterAsync(game: game);
        var block = kit.Game.Skills.Require(BlockShield);
        Assert.True(block.TryLevelData(1, out var blockLevel));
        Assert.True(kit.World.ApplyAbnormalFromSkill(block, blockLevel, player));
        player.KnownSkills[SeedOfWater] = 1;

        await CastSeedOnAsync(kit, session, player, SeedOfWater, player.ObjectId);

        Assert.Equal(1, kit.World.ElementSeedCount(player, "WATER"));
        Assert.DoesNotContain(player.Abnormals, a => a.Id == SeedOfWater);
    }

    [Fact]
    public async Task Element_seed_shared_window_extends_all_elements()
    {
        var (kit, session, player, _, _) = await EnterAsync();
        player.KnownSkills[SeedOfFire] = 1;
        player.KnownSkills[SeedOfWater] = 1;

        await CastSeedOnAsync(kit, session, player, SeedOfFire, player.ObjectId);
        Assert.Equal(1, kit.World.ElementSeedCount(player, "FIRE"));

        kit.Now = kit.Now.AddSeconds(4);
        await CastSeedOnAsync(kit, session, player, SeedOfWater, player.ObjectId);
        Assert.Equal(1, kit.World.ElementSeedCount(player, "FIRE"));
        Assert.Equal(1, kit.World.ElementSeedCount(player, "WATER"));

        kit.Now = kit.Now.AddSeconds(4);
        Assert.Equal(1, kit.World.ElementSeedCount(player, "FIRE"));
        Assert.Equal(1, kit.World.ElementSeedCount(player, "WATER"));

        kit.Now = kit.Now.AddMilliseconds(1100);
        Assert.Equal(0, kit.World.ElementSeedCount(player, "FIRE"));
        Assert.Equal(0, kit.World.ElementSeedCount(player, "WATER"));
    }

    [Fact]
    public async Task Two_water_seeds_on_self_stack_charge_when_caster_casts_twice()
    {
        var (kit, session, player, _, _) = await EnterAsync();
        player.KnownSkills[SeedOfWater] = 1;

        await CastSeedOnAsync(kit, session, player, SeedOfWater, player.ObjectId);
        Assert.Equal(1, kit.World.ElementSeedCount(player, "WATER"));
        await CastSeedOnAsync(kit, session, player, SeedOfWater, player.ObjectId);
        Assert.Equal(2, kit.World.ElementSeedCount(player, "WATER"));
    }

    [Fact]
    public async Task Seeds_cast_on_ally_do_not_count_for_caster_symphony()
    {
        var (kit, session, player, mob, _) = await EnterAsync();
        var (allySession, ally) = await kit.EnterAsync(classId: 10, race: 0, level: 80, x: player.X, y: player.Y, z: player.Z);
        ally.KnownSkills[SeedOfFire] = 1;
        ally.KnownSkills[SeedOfWater] = 1;
        player.KnownSkills[AuraSymphony] = 1;
        ally.CurMp = ally.MaxMp = 4000;

        await CastSeedOnAsync(kit, allySession, ally, SeedOfFire, ally.ObjectId);
        await CastSeedOnAsync(kit, allySession, ally, SeedOfWater, ally.ObjectId);
        Assert.Equal(0, kit.World.ElementSeedCount(player, "FIRE"));
        Assert.Equal(0, kit.World.ElementSeedCount(player, "WATER"));

        Assert.Equal(SkillProtocol.UnsuitableTerms,
            await kit.World.TrySkillUseAsync(session, AuraSymphony, MobId, CancellationToken.None));
    }

    [Fact]
    public async Task Blizzard_via_two_real_water_seeds_on_caster_debuffs_target()
    {
        var (kit, session, player, mob, _) = await EnterAsync();
        var (allySession, ally) = await kit.EnterAsync(classId: 10, race: 0, level: 80, x: player.X, y: player.Y, z: player.Z);
        ally.KnownSkills[SeedOfWater] = 1;
        player.KnownSkills[SeedOfWater] = 1;
        player.KnownSkills[Blizzard] = 1;
        ally.CurMp = ally.MaxMp = 4000;

        await CastSeedOnAsync(kit, session, player, SeedOfWater, player.ObjectId);
        Assert.Equal(1, kit.World.ElementSeedCount(player, "WATER"));
        await CastSeedOnAsync(kit, allySession, ally, SeedOfWater, player.ObjectId);
        Assert.Equal(2, kit.World.ElementSeedCount(player, "WATER"));

        int before = mob.CurHp;
        player.CastingUntilMs = 0;
        player.Intent.PendingCastSkillId = 0;
        Assert.Null(await kit.World.TrySkillUseAsync(session, Blizzard, MobId, CancellationToken.None));
        kit.World.ResolvePendingHitNow(player);
        Assert.True(mob.CurHp < before);
        Assert.Contains(mob.Abnormals, a => a.Slot.Equals("SPEED_DOWN", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Elemental_symphony_via_real_fire_and_wind_seeds_deals_damage()
    {
        var (kit, session, player, mob, _) = await EnterAsync();
        var (allySession, ally) = await kit.EnterAsync(classId: 10, race: 0, level: 80, x: player.X, y: player.Y, z: player.Z);
        player.KnownSkills[SeedOfFire] = 1;
        ally.KnownSkills[SeedOfWind] = 1;
        player.KnownSkills[ElementalSymphony] = 1;
        ally.CurMp = ally.MaxMp = 4000;

        await CastSeedOnAsync(kit, session, player, SeedOfFire, player.ObjectId);
        await CastSeedOnAsync(kit, allySession, ally, SeedOfWind, player.ObjectId);
        Assert.Equal(1, kit.World.ElementSeedCount(player, "FIRE"));
        Assert.Equal(1, kit.World.ElementSeedCount(player, "WIND"));

        int before = mob.CurHp;
        player.CastingUntilMs = 0;
        player.Intent.PendingCastSkillId = 0;
        Assert.Null(await kit.World.TrySkillUseAsync(session, ElementalSymphony, MobId, CancellationToken.None));
        kit.World.ResolvePendingHitNow(player);
        Assert.True(mob.CurHp < before);
    }

    [Fact]
    public async Task Element_seed_window_expires_all_charges_after_five_seconds()
    {
        var (kit, session, player, _, _) = await EnterAsync();
        player.KnownSkills[SeedOfWater] = 1;
        await CastSeedOnAsync(kit, session, player, SeedOfWater, player.ObjectId);
        Assert.Equal(1, kit.World.ElementSeedCount(player, "WATER"));
        kit.Now = kit.Now.AddMilliseconds(5001);
        Assert.Equal(0, kit.World.ElementSeedCount(player, "WATER"));
    }

    [Fact]
    public async Task Elemental_symphony_requires_fire_and_wind_seeds()
    {
        var (kit, session, player, mob, _) = await EnterAsync();
        player.KnownSkills[ElementalSymphony] = 1;
        long now = kit.Now.ToUnixTimeMilliseconds();
        player.Abnormals.Add(new ZoneAbnormalEntry
        {
            Id = SeedOfFire,
            Value = 1,
            SkillLevel = 1,
            ExpiresAtUnixMs = now + 60_000
        });

        Assert.Equal(SkillProtocol.UnsuitableTerms,
            await kit.World.TrySkillUseAsync(session, ElementalSymphony, MobId, CancellationToken.None));

        player.Abnormals.Add(new ZoneAbnormalEntry
        {
            Id = SeedOfWind,
            Value = 1,
            SkillLevel = 1,
            ExpiresAtUnixMs = now + 60_000
        });
        int before = mob.CurHp;
        Assert.Null(await kit.World.TrySkillUseAsync(session, ElementalSymphony, MobId, CancellationToken.None));
        kit.World.ResolvePendingHitNow(player);
        Assert.True(mob.CurHp < before);
    }

    [Theory]
    [InlineData(Inferno, "FIRE", 1)]
    [InlineData(DemonWind, "WIND", 1)]
    public async Task Single_element_storm_skills_refuse_without_enough_seeds(int skillId, string element, int have)
    {
        var (kit, session, player, mob, _) = await EnterAsync();
        player.KnownSkills[skillId] = 1;
        long now = kit.Now.ToUnixTimeMilliseconds();
        SetAcisSeedPower(player, element, have, now);

        Assert.Equal(SkillProtocol.UnsuitableTerms,
            await kit.World.TrySkillUseAsync(session, skillId, MobId, CancellationToken.None));
        Assert.Equal(0, player.CastingUntilMs);
        Assert.False(player.SkillReuseUntilMs.ContainsKey(skillId));
    }

    [Fact]
    public async Task Inferno_refuses_with_no_seeds() =>
        await Assert_refuses_with_no_seeds_async(Inferno);

    [Fact]
    public async Task Demon_wind_refuses_with_no_seeds() =>
        await Assert_refuses_with_no_seeds_async(DemonWind);

    static async Task Assert_refuses_with_no_seeds_async(int skillId)
    {
        var (kit, session, player, mob, _) = await EnterAsync();
        player.KnownSkills[skillId] = 1;
        Assert.Equal(SkillProtocol.UnsuitableTerms,
            await kit.World.TrySkillUseAsync(session, skillId, MobId, CancellationToken.None));
        Assert.Equal(0, player.CastingUntilMs);
        Assert.False(player.SkillReuseUntilMs.ContainsKey(skillId));
    }

    [Theory]
    [InlineData(ElementalAssault, "FIRE")]
    [InlineData(ElementalAssault, "WIND")]
    [InlineData(ElementalStorm, "FIRE")]
    [InlineData(ElementalStorm, "WATER")]
    public async Task Dual_element_storm_skills_refuse_when_one_seed_missing(int skillId, string only)
    {
        var (kit, session, player, mob, _) = await EnterAsync();
        player.KnownSkills[skillId] = 1;
        SetAcisSeedPower(player, only, 1, kit.Now.ToUnixTimeMilliseconds());

        Assert.Equal(SkillProtocol.UnsuitableTerms,
            await kit.World.TrySkillUseAsync(session, skillId, MobId, CancellationToken.None));
        Assert.Equal(0, player.CastingUntilMs);
        Assert.False(player.SkillReuseUntilMs.ContainsKey(skillId));
    }

    [Theory]
    [InlineData(Inferno, "FIRE", 2)]
    [InlineData(DemonWind, "WIND", 2)]
    [InlineData(ElementalAssault, "WATER", 1, "WIND", 1)]
    [InlineData(ElementalStorm, "FIRE", 1, "WATER", 1)]
    public async Task Element_seed_skills_start_cast_when_seeds_met(
        int skillId,
        string e1,
        int n1,
        string? e2 = null,
        int n2 = 0)
    {
        var (kit, session, player, mob, _) = await EnterAsync();
        player.KnownSkills[skillId] = 1;
        long now = kit.Now.ToUnixTimeMilliseconds();
        SetAcisSeedPower(player, e1, n1, now);
        if (e2 != null)
            SetAcisSeedPower(player, e2, n2, now);

        Assert.Null(await kit.World.TrySkillUseAsync(session, skillId, MobId, CancellationToken.None));
        Assert.True(player.CastingUntilMs > 0 || player.SkillReuseUntilMs.ContainsKey(skillId));
    }

    [Fact]
    public async Task Aqua_splash_hits_neighbor_within_affect_range_and_refuses_without_target()
    {
        var (kit, session, player, mob, mate) = await EnterAsync();
        Assert.NotNull(mate);
        mate!.X = mob.X + 80;
        mate.Y = mob.Y;
        mate.Z = mob.Z;

        player.KnownSkills[AquaSplash] = 1;
        int hpMob = mob.CurHp;
        int hpMate = mate.CurHp;
        session.SelectedTargetId = 0;
        int mpBefore = player.CurMp;

        var refused = await kit.World.TrySkillUseAsync(session, AquaSplash, targetObjectId: 0, CancellationToken.None);
        Assert.Equal(SkillProtocol.Target, refused);
        Assert.Equal(0, player.CastingUntilMs);
        Assert.False(player.SkillReuseUntilMs.ContainsKey(AquaSplash));
        Assert.Equal(mpBefore, player.CurMp);

        Assert.Null(await kit.World.TrySkillUseAsync(session, AquaSplash, MobId, CancellationToken.None));
        kit.World.ResolvePendingHitNow(player);
        Assert.True(mob.CurHp < hpMob);
        Assert.True(mate.CurHp < hpMate);
    }

    [Fact]
    public async Task Curse_discord_points_the_monster_at_another_monster()
    {
        var (kit, session, player, mob, mate) = await EnterAsync();
        Assert.NotNull(mate);
        player.KnownSkills[CurseDiscord] = 1;
        Assert.Null(await kit.World.TrySkillUseAsync(session, CurseDiscord, MobId, CancellationToken.None));
        kit.World.ResolvePendingHitNow(player);
        Assert.Contains(mob.Abnormals, a => a.Slot.Equals("DISTRUST", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(mate!.ObjectId, mob.AggroTargetId);
    }

    [Fact]
    public async Task Madness_applies_confused_and_picks_a_new_target()
    {
        var (kit, session, player, mob, _) = await EnterAsync();
        player.KnownSkills[Madness] = 1;
        Assert.Null(await kit.World.TrySkillUseAsync(session, Madness, MobId, CancellationToken.None));
        kit.World.ResolvePendingHitNow(player);
        Assert.Contains(mob.Abnormals, a => a.Slot.Equals("CONFUSED", StringComparison.OrdinalIgnoreCase));
        Assert.True(mob.AggroTargetId > 0 && mob.AggroTargetId != mob.ObjectId);
    }

    [Fact]
    public async Task Mana_storm_burns_mp_around_the_caster_without_a_primary()
    {
        var (kit, session, player, mob, mate) = await EnterAsync();
        Assert.NotNull(mate);
        player.KnownSkills[ManaStorm] = 1;
        session.SelectedTargetId = 0;
        Assert.Null(await kit.World.TrySkillUseAsync(session, ManaStorm, targetObjectId: 0, CancellationToken.None));
        kit.World.ResolvePendingHitNow(player);
        var storm = kit.Game.Skills.Require(ManaStorm);
        storm.TryLevelData(1, out var stormLv);
        int burned = AcisManaDamTestHelpers.ManaDamDrain(
            kit.World, player, mob, stormLv.Power, player.SpiritshotCharge);
        Assert.NotEqual((int)stormLv.Power, burned);
        Assert.Equal(500 - burned, mob.CurMp);
        Assert.Equal(500 - burned, mate!.CurMp);
    }

    [Fact]
    public async Task Volcano_refuses_without_spell_force_level_3()
    {
        var (kit, session, player, mob, _) = await EnterAsync();
        player.KnownSkills[Volcano] = 1;
        player.Inventory!.Add(MagicSymbol, 1);
        // Mobius checkCondition refuse (spell force < 3): unsuitable terms + ActionFailed (coded here).
        Assert.Equal(SkillProtocol.UnsuitableTerms,
            await kit.World.TrySkillUseAsync(session, Volcano, MobId, CancellationToken.None));
        Assert.Equal(0, player.ChannelUntilMs);
        Assert.Equal(1, player.Inventory.CountOf(MagicSymbol));
    }

    [Fact]
    public async Task Volcano_channels_and_ticks_damage_at_the_target_position()
    {
        var (kit, session, player, mob, _) = await EnterAsync();
        player.KnownSkills[Volcano] = 1;
        player.Inventory!.Add(MagicSymbol, 1);
        long now = kit.Now.ToUnixTimeMilliseconds();
        player.Abnormals.Add(new ZoneAbnormalEntry
        {
            Id = SpellForce,
            Value = 3,
            SkillLevel = 3,
            Slot = "MAGICAL_STANCE",
            ExpiresAtUnixMs = now + 15_000
        });
        int before = mob.CurHp;
        Assert.Null(await kit.World.TrySkillUseAsync(session, Volcano, MobId, CancellationToken.None));
        Assert.True(player.ChannelUntilMs > 0);
        Assert.Equal(Volcano, player.ChannelSkillId);
        Assert.Equal(0, player.Inventory.CountOf(MagicSymbol));

        kit.Now = kit.Now.AddMilliseconds(player.ChannelTickMs + 50);
        await kit.World.RunCombatTickAsync(CancellationToken.None);
        Assert.True(mob.CurHp < before, "CA1 tick must deal magic damage in affectRange");
    }

    static SkillDefinition CloneWithAbnormalType(SkillDefinition skill, string abnormalType)
    {
        var levels = new SkillLevelData[skill.MaxLevel];
        for (int i = 0; i < levels.Length; i++)
            levels[i] = skill.LevelData(i + 1);
        return new SkillDefinition(
            skill.SkillId,
            skill.Name,
            skill.Passive,
            skill.OperateType,
            skill.TargetType,
            skill.CastRange,
            skill.ReuseDelayMs,
            skill.AbnormalTimeSeconds,
            skill.IsDebuff,
            levels)
        {
            AbnormalType = abnormalType,
            MagicType = skill.MagicType,
            EffectRange = skill.EffectRange,
            AffectRange = skill.AffectRange,
            AffectRangeLevels = skill.AffectRangeLevels,
            AbnormalVisualEffect = skill.AbnormalVisualEffect,
            Trait = skill.Trait,
            ActivateRate = skill.ActivateRate,
            LvlBonusRate = skill.LvlBonusRate,
            BasicProperty = skill.BasicProperty,
            EffectPoints = skill.EffectPoints,
            UsingKinds = skill.UsingKinds,
            CastConditionBlocks = skill.CastConditionBlocks.ToArray(),
            PlayerConditions = skill.PlayerConditions,
            ChannelingTickMs = skill.ChannelingTickMs,
            MpPerChanneling = skill.MpPerChanneling,
            ChannelingSkillId = skill.ChannelingSkillId,
            CanBeDispeled = skill.CanBeDispeled
        };
    }
}
