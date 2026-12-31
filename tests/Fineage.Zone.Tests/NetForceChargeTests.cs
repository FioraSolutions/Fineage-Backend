using Fineage.Game;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Geo;
using Fineage.Zone.Net;
using System.Linq;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>Sonic Focus charges and Sonic Blaster <c>player charges="2"</c> gate.</summary>
[Trait("Category", "Integration")]
public sealed class NetForceChargeTests
{
    const int MobId = 9_300_080;
    const int SonicBlaster = 6;
    const int SonicFocus = 8;
    const int FocusedForce = 50;

    const int LongSword = 2;
    const int Club = 4;
    const int WillowStaffBigBlunt = 8;
    const int Dagger = 10;
    const int ShortBow = 13;
    const int ShortSpear = 15;
    const int GreatSword = 78;

    static SpawnCatalog Map() =>
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["force"] = new("force", true,
            [
                new SpawnNpcDefinition(MobId, 90_001, "Gremlin", NetTestKit.ElfX + 30, NetTestKit.ElfY, NetTestKit.ElfZ,
                    0, true, 50_000, 1f, 1f, 60, 0, "", "Monster",
                    Level: 1, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, ClanHelpRange: 0, Clans: [],
                    Lethalable: true)
            ])
        });

    static async Task<(NetTestKit Kit, ZoneSession Session, ZoneEntity Player, NetBridgeRecorder Rec)> GladiatorSetupAsync()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Map(), "force", new GeoEngine());
        var (session, player) = await kit.EnterAsync(classId: 2, race: 0, level: 80);
        // Fixture, not the subject: production trainer mode leaves NPC-tree rows unbought at enter, so a bare
        // level-80 Gladiator knows almost nothing. Seed the book a fully trained one has (every row its tree
        // reaches at this level), and leave the subject — BuildSkills must not drop a passive — untouched.
        foreach (var row in kit.Game.SkillTrees.FindClass(2)!.Skills.Where(e => e.GetLevel <= player.Level))
            player.KnownSkills[row.SkillId] = row.Level;
        player.KnownSkills[SonicBlaster] = 37;
        player.KnownSkills[SonicFocus] = 7;
        player.CurMp = player.MaxMp = 2000;
        var bag = player.Inventory!;
        bag.Equip(bag.Add(2523)); // Katana*Katana — dual
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, CancellationToken.None));
        return (kit, session, player, rec);
    }

    static bool Unsuitable(NetBridgeRecorder rec) =>
        rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage))
            .Any(m => ((SystemMessageMsg)m[1]!).Id == ZoneWorld.SysMsgUnsuitableTerms);

    static bool SystemMsg(NetBridgeRecorder rec, int id) =>
        rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage))
            .Any(m => ((SystemMessageMsg)m[1]!).Id == id);

    static bool UnsuitableNamesSkill(NetBridgeRecorder rec, string skillName) =>
        rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage)).Any(m =>
        {
            var msg = (SystemMessageMsg)m[1]!;
            return msg.Id == ZoneWorld.SysMsgUnsuitableTerms
                && msg.Params.Any(p => p.Contains(skillName, StringComparison.Ordinal));
        });

    static void ResolveCast(NetTestKit kit, ZoneEntity player)
    {
        kit.Now = kit.Now.AddSeconds(10);
        kit.World.ResolvePendingHitNow(player);
    }

    [Fact]
    public async Task Gladiator_skill_list_includes_learned_passives()
    {
        var (kit, _, player, _) = await GladiatorSetupAsync();
        var msg = NetEnterWorldProjector.BuildSkills(player, kit.Now.ToUnixTimeMilliseconds());
        Assert.True(msg.Skills.Length >= 10);

        var game = TestCatalogs.Game;
        bool listHasPassive = msg.Skills.Any(e =>
        {
            var template = game.Skills.Find(e.SkillId);
            return template is { Passive: true };
        });
        bool bookHasPassive = player.KnownSkills.Keys.Any(id =>
        {
            var template = game.Skills.Find(id);
            return template is { Passive: true };
        });
        Assert.True(bookHasPassive);
        Assert.True(listHasPassive);
    }

    [Fact]
    public async Task Sonic_blaster_without_force_charges_is_refused()
    {
        var (kit, session, player, rec) = await GladiatorSetupAsync();
        Assert.Equal(0, player.ForceCharges);
        Assert.Equal(SkillProtocol.UnsuitableTerms,
            await kit.World.TrySkillUseAsync(session, SonicBlaster, MobId, CancellationToken.None));
        Assert.True(Unsuitable(rec));
    }

    [Fact]
    public async Task Sonic_focus_builds_charges_then_blaster_casts()
    {
        var (kit, session, player, rec) = await GladiatorSetupAsync();
        Assert.Null(await kit.World.TrySkillUseAsync(session, SonicFocus, player.ObjectId, CancellationToken.None));
        ResolveCast(kit, player);
        Assert.Null(await kit.World.TrySkillUseAsync(session, SonicFocus, player.ObjectId, CancellationToken.None));
        ResolveCast(kit, player);
        Assert.Equal(2, player.ForceCharges);

        rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage)).Clear();
        Assert.Null(await kit.World.TrySkillUseAsync(session, SonicBlaster, MobId, CancellationToken.None));
        ResolveCast(kit, player);
        Assert.False(Unsuitable(rec));
        Assert.Equal(0, player.ForceCharges);
    }

    [Fact]
    public async Task Sonic_focus_at_max_charges_refuses_with_113_before_cast_no_mp_no_reuse()
    {
        var (kit, session, player, rec) = await GladiatorSetupAsync();
        player.ForceCharges = 7;
        int mp = player.CurMp;
        rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage)).Clear();

        // aCis L2Skill.checkCondition: NOT player Charges=max → fail with msgId 113 + addSkillName; no cast start.
        Assert.Equal(SkillProtocol.UnsuitableTerms,
            await kit.World.TrySkillUseAsync(session, SonicFocus, player.ObjectId, CancellationToken.None));
        Assert.Equal(7, player.ForceCharges);
        Assert.Equal(mp, player.CurMp);
        Assert.True(SystemMsg(rec, ZoneWorld.SysMsgUnsuitableTerms));
        Assert.False(SystemMsg(rec, ForceChargeRules.SysMsgForceMaxCapacity));
        Assert.True(UnsuitableNamesSkill(rec, "Sonic Focus"));
        Assert.False(player.SkillReuseUntilMs.ContainsKey(SonicFocus));
    }

    [Fact]
    public async Task Sonic_focus_six_to_seven_sends_max_capacity_on_hit()
    {
        var (kit, session, player, rec) = await GladiatorSetupAsync();
        player.ForceCharges = 6;
        rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage)).Clear();

        Assert.Null(await kit.World.TrySkillUseAsync(session, SonicFocus, player.ObjectId, CancellationToken.None));
        ResolveCast(kit, player);
        Assert.Equal(7, player.ForceCharges);
        Assert.True(SystemMsg(rec, ForceChargeRules.SysMsgForceMaxCapacity));
    }

    [Theory]
    [InlineData(LongSword, true)]
    [InlineData(Club, true)]
    [InlineData(2523, true)]
    [InlineData(GreatSword, true)]
    [InlineData(WillowStaffBigBlunt, true)]
    [InlineData(Dagger, false)]
    [InlineData(ShortBow, false)]
    [InlineData(ShortSpear, false)]
    public async Task Sonic_focus_weapon_gate_matches_acis_weapons_allowed(int weaponItemId, bool allowed)
    {
        var (kit, session, player, rec) = await GladiatorSetupAsync();
        player.Inventory!.Equip(player.Inventory.Add(weaponItemId));
        player.ForceCharges = 0;
        int mp = player.CurMp;
        rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage)).Clear();

        var code = await kit.World.TrySkillUseAsync(session, SonicFocus, player.ObjectId, CancellationToken.None);
        if (allowed)
        {
            Assert.Null(code);
            return;
        }

        Assert.Equal(SkillProtocol.UnsuitableTerms, code);
        Assert.Equal(mp, player.CurMp);
        Assert.True(UnsuitableNamesSkill(rec, "Sonic Focus"));
    }

    [Theory]
    [InlineData(1, 0, true)]
    [InlineData(1, 1, false)]
    [InlineData(7, 6, true)]
    [InlineData(7, 7, false)]
    public async Task Sonic_focus_charge_cap_by_skill_level(int skillLevel, int charges, bool castStarts)
    {
        var (kit, session, player, rec) = await GladiatorSetupAsync();
        player.KnownSkills[SonicFocus] = skillLevel;
        player.ForceCharges = charges;
        int mp = player.CurMp;
        rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage)).Clear();

        var code = await kit.World.TrySkillUseAsync(session, SonicFocus, player.ObjectId, CancellationToken.None);
        if (castStarts)
            Assert.Null(code);
        else
        {
            Assert.Equal(SkillProtocol.UnsuitableTerms, code);
            Assert.Equal(mp, player.CurMp);
            Assert.True(SystemMsg(rec, ZoneWorld.SysMsgUnsuitableTerms));
        }
    }

    static async Task<(NetTestKit Kit, ZoneSession Session, ZoneEntity Player, NetBridgeRecorder Rec)> TyrantSetupAsync()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync(classId: 48, race: 3, level: 80);
        player.KnownSkills[FocusedForce] = 7;
        player.CurMp = player.MaxMp = 2000;
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        return (kit, session, player, rec);
    }

    [Fact]
    public async Task Focused_force_without_fist_weapon_is_refused()
    {
        var (kit, session, player, rec) = await TyrantSetupAsync();
        rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage)).Clear();
        Assert.Equal(SkillProtocol.UnsuitableTerms,
            await kit.World.TrySkillUseAsync(session, FocusedForce, player.ObjectId, CancellationToken.None));
        Assert.True(UnsuitableNamesSkill(rec, "Focused Force"));
    }

    [Fact]
    public async Task Focused_force_with_fist_builds_charges_dual_refused()
    {
        var (kit, session, player, rec) = await TyrantSetupAsync();
        player.Inventory!.Equip(player.Inventory.Add(SpikedGloves));
        rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage)).Clear();
        Assert.Null(await kit.World.TrySkillUseAsync(session, FocusedForce, player.ObjectId, CancellationToken.None));
        ResolveCast(kit, player);
        Assert.Equal(1, player.ForceCharges);

        player.Inventory!.Equip(player.Inventory.Add(2523));
        rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage)).Clear();
        Assert.Equal(SkillProtocol.UnsuitableTerms,
            await kit.World.TrySkillUseAsync(session, FocusedForce, player.ObjectId, CancellationToken.None));
        Assert.True(UnsuitableNamesSkill(rec, "Focused Force"));
    }

    [Fact]
    public async Task Sonic_focus_at_max_while_running_leaves_run_untouched_and_sends_no_move_state()
    {
        var (kit, session, player, rec) = await GladiatorSetupAsync();
        player.ForceCharges = 7;
        Assert.Null(await kit.World.TryMoveAsync(session, player.X + 5000, player.Y, player.Z, CancellationToken.None));
        Assert.True(player.MoveActive);
        lock (rec.Calls)
            rec.Calls.Clear();

        Assert.Equal(SkillProtocol.UnsuitableTerms,
            await kit.World.TrySkillUseAsync(session, SonicFocus, player.ObjectId, CancellationToken.None));

        // Mobius refusal = SystemMessage + ActionFailed only: the run is never stopped and no
        // MoveState is re-sent. The leg (dest = X + 5000) survives the refusal untouched.
        Assert.True(player.MoveActive);
        Assert.Equal(player.X + 5000, player.MoveDestX);
        Assert.Empty(MoveVisibilityMailbox.MovesFor(rec, player.ObjectId, player.ObjectId));
    }

    [Fact]
    public async Task Sonic_focus_sends_etc_status_when_charges_change()
    {
        var (kit, session, player, rec) = await GladiatorSetupAsync();
        rec.Of(nameof(IWorldEventPublisher.FanoutEtcStatusUpdate)).Clear();
        Assert.Null(await kit.World.TrySkillUseAsync(session, SonicFocus, player.ObjectId, CancellationToken.None));
        ResolveCast(kit, player);
        Assert.Equal(1, player.ForceCharges);
        var status = rec.Of(nameof(IWorldEventPublisher.FanoutEtcStatusUpdate))
            .Select(m => (EtcStatusUpdateMsg)m[1]!)
            .Last();
        Assert.Equal(1, status.Charges);
    }

    // Mobius 345/346: <for> PhysicalAttack on the victim + <selfEffects> FocusEnergy (charge=7) on the caster.
    // The self-cast intercept used to swallow these skills whole ("unsuitable terms", no damage, no charge).
    const int SonicRage = 345;
    const int RagingForce = 346;
    const int SpikedGloves = 253; // fist — 346 requires DUALFIST (FIST in ConditionUsingItemType)

    [Theory]
    [InlineData(SonicRage, 2523)]   // DUAL
    [InlineData(RagingForce, SpikedGloves)]
    public async Task Sonic_rage_family_damages_target_and_charges_caster(int skillId, int weaponItemId)
    {
        var (kit, session, player, rec) = await GladiatorSetupAsync();
        player.Inventory!.Equip(player.Inventory!.Add(weaponItemId));
        player.KnownSkills[skillId] = 1;
        Assert.True(kit.World.TryGetEntity(MobId, out var mob));
        int mobHpBefore = mob!.CurHp;
        rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage)).Clear();

        Assert.Null(await kit.World.TrySkillUseAsync(session, skillId, MobId, CancellationToken.None));
        ResolveCast(kit, player);

        Assert.False(Unsuitable(rec), "combat FocusEnergy skill must not be refused as unsuitable terms");
        Assert.True(mob.CurHp < mobHpBefore, $"mob hp {mobHpBefore} -> {mob.CurHp}");
        Assert.Equal(1, player.ForceCharges);
    }

    [Fact]
    public async Task Force_charges_decay_after_ten_minutes_idle()
    {
        var (kit, session, player, _) = await GladiatorSetupAsync();
        Assert.Null(await kit.World.TrySkillUseAsync(session, SonicFocus, player.ObjectId, CancellationToken.None));
        ResolveCast(kit, player);
        Assert.Equal(1, player.ForceCharges);
        Assert.True(player.ForceChargeResetAtUnixMs > 0);

        kit.AdvanceToTickCovering(player.ForceChargeResetAtUnixMs + 1);
        kit.World.StepSimulation();
        Assert.Equal(0, player.ForceCharges);
        Assert.Equal(0, player.ForceChargeResetAtUnixMs);
    }

    [Fact]
    public async Task Sonic_focus_deducts_25_hp_once_with_skill_cost_flag_and_zero_on_reject()
    {
        var (kit, session, player, rec) = await GladiatorSetupAsync();
        player.CurHp = player.MaxHp = 1000;
        rec.Calls.Clear();

        Assert.Null(await kit.World.TrySkillUseAsync(session, SonicFocus, player.ObjectId, CancellationToken.None));
        // HP cost is paid at hit time, not cast start.
        Assert.Equal(1000, player.CurHp);

        ResolveCast(kit, player);
        Assert.Equal(975, player.CurHp);
        Assert.Equal(1, player.ForceCharges);
        Assert.Contains(rec.Of(nameof(IWorldEventPublisher.FanoutStatusUpdate)), args =>
            args[1] is StatusUpdateMsg st && st.HpIsSkillCost &&
            st.AttributeIds.Contains(InterludeStatus.CurHp) && st.Values.Contains(975));
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutAttackState)));

        // Rejected cast (CurHp <= 25) deducts 0 HP.
        player.CurHp = 25;
        kit.Now = kit.Now.AddSeconds(5);
        rec.Calls.Clear();
        Assert.Equal(SkillProtocol.Hp,
            await kit.World.TrySkillUseAsync(session, SonicFocus, player.ObjectId, CancellationToken.None));
        Assert.Equal(25, player.CurHp);
    }

    [Fact]
    public async Task Npc_physical_attack_emits_attack_state_to_watchers()
    {
        var (kit, session, player, rec) = await GladiatorSetupAsync();
        player.CurHp = player.MaxHp = 5000;
        Assert.True(kit.World.TryGetEntity(MobId, out var mob));
        rec.Calls.Clear();

        // Provoke the mob with Sonic Blaster (after 2 charges) or direct melee so it swings back physically.
        Assert.Null(await kit.World.TryAttackAsync(session, MobId, CancellationToken.None));
        for (int i = 0; i < 40; i++)
        {
            kit.Now = kit.Now.AddMilliseconds(100);
            kit.World.StepSimulation();
            if (rec.Of(nameof(IWorldEventPublisher.FanoutAttackState))
                .Any(args => args[1] is AttackMsg atk && atk.AttackerObjectId == MobId && atk.TargetObjectId == player.ObjectId))
                break;
        }

        Assert.Contains(rec.Of(nameof(IWorldEventPublisher.FanoutAttackState)), args =>
            args[1] is AttackMsg atk && atk.AttackerObjectId == MobId && atk.TargetObjectId == player.ObjectId);
    }
}