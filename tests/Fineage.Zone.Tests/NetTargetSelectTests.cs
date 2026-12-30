using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Net;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Mobius <c>Player.setTarget</c> over Net: a click on a creature answers with <c>MyTargetSelected</c>
/// (<c>target.isAutoAttackable(player) ? player.getLevel() - target.getLevel() : 0</c>) plus the target's
/// <c>StatusUpdate</c> MAX_HP/CUR_HP, and the action table's next-target / panel-attack rows reach the world.
/// </summary>
[Trait("Category", "Integration")]
public sealed class NetTargetSelectTests
{
    const int MobId = 9_300_001;
    const int GuideId = 9_300_002;
    const int DeathSpike = 1148;
    const int CursedBone = 2508;

    static SpawnCatalog Map(int x, int y, int z) =>
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["targets"] = new("targets", true,
            [
                new SpawnNpcDefinition(MobId, 90000 + 1, "Gremlin", x + 250, y, z, 0, true, 50_000, 1f, 1f, 60, 0, "", "Monster",
                    Level: 1, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, ClanHelpRange: 0, Clans: [],
                    Lethalable: true),
                new SpawnNpcDefinition(GuideId, 90000 + 2, "Guide", x + 300, y, z, 0, false, 50_000, 1f, 1f, 60, 0, "", "Folk",
                    Level: 1, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, ClanHelpRange: 0, Clans: [],
                    Lethalable: true)
            ])
        });

    static async Task<(NetTestKit Kit, ZoneSession Session, ZoneEntity Player, NetBridgeRecorder Rec)> SetupAsync()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Map(NetTestKit.ElfX, NetTestKit.ElfY, NetTestKit.ElfZ), "targets");
        var (session, player) = await kit.EnterAsync();
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        Assert.Contains(MobId, player.Knownlist);
        return (kit, session, player, rec);
    }

    [Fact]
    public async Task Attackable_target_gets_the_level_delta_colour_and_its_hp()
    {
        var (kit, session, player, rec) = await SetupAsync();
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        mob.Level = player.Level - 3;

        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, default));

        Assert.Equal(MobId, session.SelectedTargetId);
        var selected = SelfTargetSelected(rec);
        Assert.Equal(MobId, (int)selected[1]!);
        Assert.Equal(3, (int)selected[2]!);

        // Mobius setTarget also sends the target's HP so the target window can draw a bar.
        var hp = Assert.IsType<StatusUpdateMsg>(
            Assert.Single(rec.Of(nameof(IWorldEventPublisher.FanoutStatusUpdate)))[1]);
        Assert.Equal(MobId, hp.ObjectId);
        Assert.Contains(InterludeStatus.MaxHp, hp.AttributeIds);
        Assert.Contains(InterludeStatus.CurHp, hp.AttributeIds);
    }

    [Fact]
    public async Task Friendly_npc_gets_colour_zero_not_a_level_delta()
    {
        var (kit, session, player, rec) = await SetupAsync();
        Assert.True(kit.World.TryGetEntityById(GuideId, out var guide));
        guide.Level = player.Level + 10;

        Assert.Null(await kit.World.TrySelectTargetAsync(session, GuideId, default));

        var selected = SelfTargetSelected(rec);
        Assert.Equal(GuideId, (int)selected[1]!);
        Assert.Equal(0, (int)selected[2]!);
    }

    /// <summary>
    /// Players are selectable like any other creature in Mobius. Blocking them left the client unable to
    /// target another player, so their nameplate, level and HP window never opened in multiplayer.
    /// </summary>
    [Fact]
    public async Task A_pvp_flagged_player_is_selectable_with_the_level_delta_colour()
    {
        var (kit, session, player, rec) = await SetupAsync();
        var (otherSession, otherPlayer) = await kit.EnterAsync();
        otherPlayer.Level = player.Level + 4;
        otherPlayer.PvpFlagged = true;

        Assert.Null(await kit.World.TrySelectTargetAsync(session, otherSession.ObjectId, default));

        Assert.Equal(otherSession.ObjectId, session.SelectedTargetId);
        var selected = SelfTargetSelected(rec);
        Assert.Equal(otherSession.ObjectId, (int)selected[1]!);
        // A flagged player is auto-attackable, so the colour is the level delta rather than the friendly 0.
        Assert.Equal(-4, (int)selected[2]!);

        var hp = Assert.IsType<StatusUpdateMsg>(
            Assert.Single(rec.Of(nameof(IWorldEventPublisher.FanoutStatusUpdate)))[1]);
        Assert.Equal(otherSession.ObjectId, hp.ObjectId);
    }

    [Fact]
    public async Task An_unflagged_player_is_selectable_and_white()
    {
        var (kit, session, player, rec) = await SetupAsync();
        var (otherSession, otherPlayer) = await kit.EnterAsync();
        otherPlayer.Level = player.Level + 4;

        Assert.Null(await kit.World.TrySelectTargetAsync(session, otherSession.ObjectId, default));

        Assert.Equal(otherSession.ObjectId, session.SelectedTargetId);
        var selected = SelfTargetSelected(rec);
        Assert.Equal(0, (int)selected[2]!);
    }

    [Fact]
    public async Task Peer_in_aoi_receives_target_selected_with_selector_id()
    {
        var (kit, session, player, rec) = await SetupAsync();
        var (otherSession, _) = await kit.EnterAsync();
        Assert.Contains(otherSession.ObjectId, player.Knownlist);
        lock (rec.Calls)
            rec.Calls.Clear();

        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, default));

        var peer = Assert.Single(
            rec.Of(nameof(IWorldEventPublisher.FanoutTargetSelected)),
            c => c.Length > 3 && (int)c[3]! == session.ObjectId);
        Assert.Equal(MobId, (int)peer[1]!);
        Assert.Equal(0, (int)peer[2]!);
        var audience = Assert.IsAssignableFrom<IReadOnlyList<int>>(peer[0]);
        Assert.Contains(otherSession.ObjectId, audience);
        Assert.DoesNotContain(session.ObjectId, audience);
    }

    static object?[] SelfTargetSelected(NetBridgeRecorder rec) =>
        Assert.Single(
            rec.Of(nameof(IWorldEventPublisher.FanoutTargetSelected)),
            c => c.Length <= 3 || (int)c[3]! == 0);

    [Fact]
    public async Task Selecting_yourself_is_colour_zero()
    {
        var (kit, session, player, rec) = await SetupAsync();

        Assert.Null(await kit.World.TrySelectTargetAsync(session, session.ObjectId, default));

        Assert.Equal(session.ObjectId, session.SelectedTargetId);
        // Own pawn: Mobius sends colour 0 and no HP block, so a self-target draws as white without a bar.
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutTargetSelected)));
    }

    [Fact]
    public async Task Next_target_action_selects_the_nearest_hostile()
    {
        var (kit, session, player, rec) = await SetupAsync();

        Assert.Null(await kit.World.TryCharacterActionAsync(session, ActionProtocol.NextTarget, 0, default));

        Assert.Equal(MobId, session.SelectedTargetId);
        var selected = SelfTargetSelected(rec);
        Assert.Equal(MobId, (int)selected[1]!);
    }

    [Fact]
    public async Task Panel_attack_action_reaches_the_world()
    {
        var (kit, session, player, rec) = await SetupAsync();

        // Action 2 with nothing selected is the same "no target" answer as AttackRequest.
        Assert.Equal(0, session.SelectedTargetId);
        string? error = await kit.World.TryCharacterActionAsync(session, ActionProtocol.Attack, 0, default);

        Assert.Equal("attack", error);
        Assert.Equal(0, player.Intent.AutoAttackTargetId);
    }

    /// <summary>
    /// Mobius <c>RequestTargetCanceld</c>. Before this the client cleared its own selection and the zone
    /// kept the old one, so a skill or attack with no explicit target still aimed at whatever was clicked last.
    /// </summary>
    [Fact]
    public async Task Cancelling_the_target_clears_the_zone_selection_and_announces_it()
    {
        var (kit, session, player, rec) = await SetupAsync();
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, default));
        Assert.Equal(MobId, session.SelectedTargetId);

        Assert.Null(await kit.World.TryCancelTargetAsync(session, default));

        Assert.Equal(0, session.SelectedTargetId);
        Assert.Equal(0, player.Intent.AutoAttackTargetId);
        var unselected = Assert.Single(rec.Of(nameof(IWorldEventPublisher.FanoutTargetUnselected)));
        Assert.Equal(MobId, (int)unselected[1]!);

        // A second cancel has nothing to unselect and must not upset the client with a stale id.
        Assert.Null(await kit.World.TryCancelTargetAsync(session, default));
        var again = rec.Of(nameof(IWorldEventPublisher.FanoutTargetUnselected)).Last();
        Assert.Equal(0, (int)again[1]!);
    }

    /// <summary>Cancelling also stops the auto-attack, or the next swing would re-target the dropped mob.</summary>
    [Fact]
    public async Task Cancelling_the_target_stops_the_running_auto_attack()
    {
        var (kit, session, player, rec) = await SetupAsync();

        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, default));
        player.Intent.AutoAttackTargetId = MobId;

        Assert.Null(await kit.World.TryCancelTargetAsync(session, default));

        Assert.Equal(0, player.Intent.AutoAttackTargetId);
    }

    /// <summary>
    /// Mobius <c>RequestTargetCanceld</c> with <c>_unselect == 0</c>: while a cast is in flight Escape aborts the cast
    /// (<c>player.abortCast()</c>) and leaves the target alone — the second press is what drops it.
    /// </summary>
    [Fact]
    public async Task Cancelling_while_casting_aborts_the_cast_and_keeps_the_target()
    {
        var (kit, session, player, rec) = await SetupAsync();
        player.KnownSkills[DeathSpike] = 1;
        player.Inventory!.Add(CursedBone, 5);
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, default));
        Assert.Null(await kit.World.TrySkillUseAsync(session, DeathSpike, MobId, default));
        Assert.NotNull(player.PendingHit);
        rec.Calls.Clear();

        Assert.Null(await kit.World.TryCancelTargetAsync(session, default));

        Assert.Null(player.PendingHit);
        Assert.Equal(0, player.CastingUntilMs);
        Assert.Equal(MobId, session.SelectedTargetId);
        Assert.NotEmpty(rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillCanceled)));
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutTargetUnselected)));
    }

    /// <summary>Mobius onMagicHitTimer keeps hpConsume for the hit: an aborted cast never charges it.</summary>
    [Fact]
    public async Task An_aborted_cast_does_not_charge_the_skill_hp_cost()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Map(NetTestKit.ElfX, NetTestKit.ElfY, NetTestKit.ElfZ), "targets");
        var (session, player) = await kit.EnterAsync(classId: 25, race: 0, level: 70);
        var (bridge, _) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        const int bodyToMind = 1157;
        player.KnownSkills[bodyToMind] = 1;
        player.CurHp = player.MaxHp;
        int hpBefore = player.CurHp;
        Assert.Null(await kit.World.TrySkillUseAsync(session, bodyToMind, targetObjectId: 0, default));
        Assert.NotNull(player.PendingHit);

        Assert.Null(await kit.World.TryCancelTargetAsync(session, default));

        Assert.Equal(hpBefore, player.CurHp);
    }

    /// <summary>
    /// Mobius NpcAction still <c>setTarget</c>s a corpse; only the second click (attack) checks AlikeDead.
    /// Rejecting dead NPCs caused <c>[Net] zone reject target</c> when clicking a kill for spoil/look.
    /// </summary>
    [Fact]
    public async Task A_dead_npc_is_still_selectable()
    {
        var (kit, session, player, rec) = await SetupAsync();
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        mob.CurHp = 0;
        mob.Dead = true;

        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, default));

        Assert.Equal(MobId, session.SelectedTargetId);
        var selected = SelfTargetSelected(rec);
        Assert.Equal(MobId, (int)selected[1]!);
        var hp = Assert.IsType<StatusUpdateMsg>(
            Assert.Single(rec.Of(nameof(IWorldEventPublisher.FanoutStatusUpdate)))[1]);
        Assert.Equal(0, hp.Values[Array.IndexOf(hp.AttributeIds, InterludeStatus.CurHp)]);
    }

    /// <summary>
    /// Mobius ItemAction targets ground drops. SelectTarget for a bag drop must not Reject —
    /// that was the spam after inventory drop when the client fell through to SelectTarget.
    /// </summary>
    [Fact]
    public async Task A_ground_item_is_selectable_with_colour_zero_and_no_hp_block()
    {
        var (kit, session, player, rec) = await SetupAsync();
        const int adena = 57;
        player.Inventory!.Add(adena, 1000);
        var stack = player.Inventory.FindByItemId(adena)!;
        Assert.Null(await kit.World.TryDropItemAsync(
            session, stack.ObjectId, 100, player.X + 40, player.Y, player.Z, default));
        int groundId = ((DropItemMsg)Assert.Single(rec.Of(nameof(IWorldEventPublisher.FanoutDropItem)))[1]!).ObjectId;
        Assert.Contains(groundId, player.Knownlist);
        rec.Calls.Clear();

        Assert.Null(await kit.World.TrySelectTargetAsync(session, groundId, default));

        Assert.Equal(groundId, session.SelectedTargetId);
        var selected = SelfTargetSelected(rec);
        Assert.Equal(groundId, (int)selected[1]!);
        Assert.Equal(0, (int)selected[2]!);
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutStatusUpdate)));
    }

    static int PeerTargetSelectCount(NetBridgeRecorder rec, int selectorObjectId) =>
        rec.Of(nameof(IWorldEventPublisher.FanoutTargetSelected))
            .Count(c => c.Length > 3 && (int)c[3]! == selectorObjectId);

    /// <summary>BE-9 (#1426): unchanged target id must not spam peers with another TargetSelected.</summary>
    [Fact]
    public async Task Re_selecting_the_same_valid_target_does_not_fan_to_peers()
    {
        var (kit, session, player, rec) = await SetupAsync();
        var (otherSession, _) = await kit.EnterAsync();
        Assert.Contains(otherSession.ObjectId, player.Knownlist);

        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, default));
        Assert.Equal(1, PeerTargetSelectCount(rec, session.ObjectId));

        lock (rec.Calls)
            rec.Calls.Clear();
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, default));
        Assert.Equal(0, PeerTargetSelectCount(rec, session.ObjectId));
        Assert.NotEmpty(SelfTargetSelected(rec));
    }

    [Fact]
    public async Task Select_A_then_B_then_A_reaches_peers_three_times()
    {
        var (kit, session, player, rec) = await SetupAsync();
        var (otherSession, _) = await kit.EnterAsync();
        Assert.Contains(otherSession.ObjectId, player.Knownlist);

        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, default));
        Assert.Null(await kit.World.TrySelectTargetAsync(session, GuideId, default));
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, default));

        Assert.Equal(3, PeerTargetSelectCount(rec, session.ObjectId));
    }

    [Fact]
    public async Task Select_A_clear_then_A_reaches_peers_again()
    {
        var (kit, session, player, rec) = await SetupAsync();
        var (otherSession, _) = await kit.EnterAsync();
        Assert.Contains(otherSession.ObjectId, player.Knownlist);

        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, default));
        Assert.Null(await kit.World.TryCancelTargetAsync(session, default));
        lock (rec.Calls)
            rec.Calls.Clear();
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, default));

        Assert.Equal(1, PeerTargetSelectCount(rec, session.ObjectId));
    }

    [Fact]
    public async Task Same_target_twice_is_refused_when_target_left_knownlist_between_clicks()
    {
        var (kit, session, player, rec) = await SetupAsync();
        var (otherSession, _) = await kit.EnterAsync();
        Assert.Contains(otherSession.ObjectId, player.Knownlist);

        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, default));
        player.Knownlist.Remove(MobId);
        lock (rec.Calls)
            rec.Calls.Clear();

        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, default));
        Assert.Equal(MobId, session.SelectedTargetId);
        Assert.Equal(0, PeerTargetSelectCount(rec, session.ObjectId));
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutTargetSelected)));
    }

    [Fact]
    public async Task Second_select_on_same_npc_still_talks_and_attacks()
    {
        var (kit, session, player, rec) = await SetupAsync();

        Assert.Null(await kit.World.TrySelectTargetAsync(session, GuideId, default));
        Assert.Null(await kit.World.TrySelectTargetAsync(session, GuideId, default));
        Assert.Null(await kit.World.TryNpcTalkAsync(session, GuideId, default));

        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, default));
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, default));
        Assert.Null(await kit.World.TryAttackAsync(session, MobId, default, forced: true));
        Assert.Equal(MobId, player.Intent.AutoAttackTargetId);
    }

    /// <summary>Mobius Action on a missing objectId is ActionFailed — never a protocol Reject.</summary>
    [Fact]
    public async Task A_missing_object_is_a_soft_miss_not_a_reject()
    {
        var (kit, session, player, rec) = await SetupAsync();
        session.SelectedTargetId = MobId;

        Assert.Null(await kit.World.TrySelectTargetAsync(session, 9_999_999, default));

        Assert.Equal(MobId, session.SelectedTargetId);
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutTargetSelected)));
    }
}
