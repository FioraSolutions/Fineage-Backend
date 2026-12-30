using Fineage.Accounts;
using Fineage.Game.Services;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// BE-2 (#1426): <c>TargetCancelRequest</c> Escape vs Unselect and aftercast protection.
/// BE-11 (#1426): death during cast before hit, revive hygiene, and target death before hit.
/// </summary>
[Trait("Category", "Integration")]
public sealed class TargetCancelEscapeUnselectTests
{
    const int MobId = 9_300_001;
    const int WindStrike = 1177;
    const int PowerStrike = 3;
    const int SquiresSword = 2369;
    const int Might = 1068;
    const int Heal = 1011;
    const int SummonKatTheCat = 1111;
    const int Return = 1050;
    const int ScrollOfEscape = 736;
    const int ShieldStun = 92;
    const int CrystalD = 1458;
    const int WildernessX = 48_000, WildernessY = -100_000, WildernessZ = -3_500;

    static SpawnCatalog Map(int x, int y, int z) =>
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["targets"] = new("targets", true,
            [
                new SpawnNpcDefinition(MobId, 90000 + 1, "Gremlin", x + 250, y, z, 0, true, 50_000, 1f, 1f, 60, 0, "", "Monster",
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
        player.KnownSkills[WindStrike] = 1;
        player.CurMp = player.MaxMp = 5000;
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, default));
        return (kit, session, player, rec);
    }

    /// <summary>Level 40 caster so death does not clamp MP after <see cref="ZoneWorld.RefreshPlayerMaxima"/>.</summary>
    static async Task<(NetTestKit Kit, ZoneSession Session, ZoneEntity Player, NetBridgeRecorder Rec)> SetupWindStrikeDeathCastAsync()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Map(NetTestKit.ElfX, NetTestKit.ElfY, NetTestKit.ElfZ), "targets");
        var (session, player) = await kit.EnterAsync(classId: 25, level: 40);
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        player.KnownSkills[WindStrike] = 1;
        player.CurMp = player.MaxMp;
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, default));
        return (kit, session, player, rec);
    }

    static async Task<(long CastEnd, long HitDue)> StartWindStrikeCastAsync(NetTestKit kit, ZoneSession session, ZoneEntity player)
    {
        Assert.Null(await kit.World.TrySkillUseAsync(session, WindStrike, MobId, default));
        Assert.NotNull(player.PendingHit);
        Assert.True(player.CastAbortUntilMs > kit.Now.ToUnixTimeMilliseconds());
        return (player.CastingUntilMs, player.PendingHit.DueUnixMs);
    }

    static async Task<(NetTestKit Kit, ZoneSession Session, ZoneEntity Player, NetBridgeRecorder Rec)> SetupFighterAftercastAsync()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Map(NetTestKit.ElfX, NetTestKit.ElfY, NetTestKit.ElfZ), "targets");
        var (session, player) = await kit.EnterAsync(classId: HumanClasses.Fighter, level: 40);
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        player.Inventory!.Equip(player.Inventory.Add(SquiresSword));
        player.KnownSkills[PowerStrike] = 1;
        player.CurMp = player.MaxMp = 5000;
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        kit.World.TeleportPlayer(session, mob.X - 10, mob.Y, mob.Z);
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, default));
        return (kit, session, player, rec);
    }

    static async Task<(long CastEnd, long HitDue)> StartPowerStrikeCastAsync(NetTestKit kit, ZoneSession session, ZoneEntity player)
    {
        Assert.Null(await kit.World.TrySkillUseAsync(session, PowerStrike, MobId, default));
        Assert.NotNull(player.PendingHit);
        long castEnd = player.CastingUntilMs;
        long hitDue = player.PendingHit.DueUnixMs;
        Assert.True(castEnd > hitDue, "Power Strike lv1 must expose server aftercast (coolTimeMs > 0)");
        Assert.True(player.CastAbortUntilMs > kit.Now.ToUnixTimeMilliseconds());
        return (castEnd, hitDue);
    }

    static long AdvanceToAftercast(NetTestKit kit, ZoneEntity player, long hitDue, long castEnd)
    {
        Assert.True(castEnd > hitDue);
        kit.Now = DateTimeOffset.FromUnixTimeMilliseconds(hitDue + 1);
        kit.World.ResolvePendingHitNow(player);
        Assert.Null(player.PendingHit);
        Assert.True(player.CastingUntilMs > kit.Now.ToUnixTimeMilliseconds());
        Assert.True(kit.Now.ToUnixTimeMilliseconds() >= player.CastAbortUntilMs);
        return player.CastingUntilMs;
    }

    static async Task AssertEscapeAbortsActiveCastBeforeHit(NetTestKit kit, ZoneSession session, ZoneEntity player,
        NetBridgeRecorder rec, Func<Task> startCast)
    {
        await startCast();
        long now = kit.Now.ToUnixTimeMilliseconds();
        Assert.True(player.CastingUntilMs > now);
        Assert.True(player.CastAbortUntilMs > now);
        rec.Calls.Clear();

        Assert.Null(await kit.World.TryCancelTargetAsync(session, unselect: false, default));

        Assert.Equal(0, player.CastingUntilMs);
        Assert.Equal(0, player.CastAbortUntilMs);
        Assert.NotEmpty(rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillCanceled)));
    }

    [Fact]
    public async Task Unselect_clears_target_but_never_aborts_an_active_cast_and_skill_still_hits()
    {
        var (kit, session, player, rec) = await SetupAsync();
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        int hpBefore = mob.CurHp;
        var (castEnd, hitDue) = await StartWindStrikeCastAsync(kit, session, player);
        rec.Calls.Clear();

        Assert.Null(await kit.World.TryCancelTargetAsync(session, unselect: true, default));

        Assert.NotNull(player.PendingHit);
        Assert.Equal(castEnd, player.CastingUntilMs);
        Assert.Equal(0, session.SelectedTargetId);
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillCanceled)));
        Assert.NotEmpty(rec.Of(nameof(IWorldEventPublisher.FanoutTargetUnselected)));

        kit.Now = DateTimeOffset.FromUnixTimeMilliseconds(hitDue);
        kit.World.ResolvePendingHitNow(player);
        Assert.True(mob.CurHp < hpBefore, "Unselect must not cancel the pending hit");
    }

    [Fact]
    public async Task Unselect_with_no_target_selected_is_a_no_op()
    {
        var (kit, session, _, rec) = await SetupAsync();
        session.SelectedTargetId = 0;
        rec.Calls.Clear();

        Assert.Null(await kit.World.TryCancelTargetAsync(session, unselect: true, default));

        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutTargetUnselected)));
    }

    [Fact]
    public async Task Escape_before_hit_aborts_cast_and_keeps_target()
    {
        var (kit, session, player, rec) = await SetupAsync();
        await StartWindStrikeCastAsync(kit, session, player);
        rec.Calls.Clear();

        Assert.Null(await kit.World.TryCancelTargetAsync(session, unselect: false, default));

        Assert.Null(player.PendingHit);
        Assert.Equal(0, player.CastingUntilMs);
        Assert.Equal(MobId, session.SelectedTargetId);
        Assert.NotEmpty(rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillCanceled)));
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutTargetUnselected)));
    }

    [Fact]
    public async Task Escape_before_hit_aborts_self_buff_cast()
    {
        var (kit, session, player, rec) = await SetupAsync();
        player.KnownSkills[Might] = 1;
        await AssertEscapeAbortsActiveCastBeforeHit(kit, session, player, rec, async () =>
        {
            Assert.Null(await kit.World.TrySkillUseAsync(session, Might, player.ObjectId, default));
            Assert.NotNull(player.PendingHit);
        });
    }

    [Fact]
    public async Task Escape_before_hit_aborts_heal_cast()
    {
        var (kit, session, player, rec) = await SetupAsync();
        player.KnownSkills[Heal] = 1;
        player.CurHp = Math.Max(1, player.CurHp / 2);
        await AssertEscapeAbortsActiveCastBeforeHit(kit, session, player, rec, async () =>
        {
            Assert.Null(await kit.World.TrySkillUseAsync(session, Heal, player.ObjectId, default));
            Assert.NotNull(player.PendingHit);
        });
    }

    [Fact]
    public async Task Escape_before_hit_aborts_summon_cast()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Map(NetTestKit.ElfX + 400, NetTestKit.ElfY, NetTestKit.ElfZ), "targets");
        var (session, player) = await kit.EnterAsync(classId: 25, race: 1, level: 40);
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        player.KnownSkills[SummonKatTheCat] = 1;
        player.Inventory!.Add(CrystalD, 10);
        player.CurMp = player.MaxMp = 5000;

        await AssertEscapeAbortsActiveCastBeforeHit(kit, session, player, rec, async () =>
        {
            Assert.Null(await kit.World.TrySkillUseAsync(session, SummonKatTheCat, targetObjectId: 0, default));
            Assert.Null(kit.World.SummonOfOnStep(player));
            Assert.True(player.CastingUntilMs > kit.Now.ToUnixTimeMilliseconds());
        });
    }

    [Fact]
    public async Task Escape_before_hit_aborts_return_skill_cast()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Map(NetTestKit.ElfX, NetTestKit.ElfY, NetTestKit.ElfZ), "targets");
        var (session, player) = await kit.EnterAsync(classId: 25);
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        kit.World.TeleportPlayer(session, WildernessX, WildernessY, WildernessZ);
        player.KnownSkills[Return] = 2;
        player.CurMp = player.MaxMp = 500;

        await AssertEscapeAbortsActiveCastBeforeHit(kit, session, player, rec, async () =>
        {
            Assert.Null(await kit.World.TrySkillUseAsync(session, Return, targetObjectId: 0, default));
            Assert.NotNull(player.PendingHit);
        });
    }

    [Fact]
    public async Task Escape_before_hit_aborts_scroll_of_escape_cast()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync(classId: HumanClasses.Fighter);
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        int scroll = player.Inventory!.Add(ScrollOfEscape, 1).ObjectId;

        await AssertEscapeAbortsActiveCastBeforeHit(kit, session, player, rec, async () =>
        {
            Assert.Null(await kit.World.TryUseItemAsync(session, scroll, default));
            Assert.True(player.CastingUntilMs > kit.Now.ToUnixTimeMilliseconds());
        });
    }

    [Fact]
    public async Task Escape_after_hit_preserves_aftercast_but_can_drop_target()
    {
        var (kit, session, player, rec) = await SetupFighterAftercastAsync();
        var (castEnd, hitDue) = await StartPowerStrikeCastAsync(kit, session, player);
        castEnd = AdvanceToAftercast(kit, player, hitDue, castEnd);
        rec.Calls.Clear();

        Assert.Null(await kit.World.TryCancelTargetAsync(session, unselect: false, default));

        Assert.Equal(castEnd, player.CastingUntilMs);
        Assert.Equal(0, session.SelectedTargetId);
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillCanceled)));
        Assert.NotEmpty(rec.Of(nameof(IWorldEventPublisher.FanoutTargetUnselected)));
    }

    [Fact]
    public async Task Stun_during_aftercast_still_clears_the_full_cast()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, SpawnCatalog.LoadDefault(), "elven_starting");
        var (session, player) = await kit.EnterAsync(classId: 25, x: 0, y: 0, z: 0);
        long future = kit.Now.ToUnixTimeMilliseconds() + 5_000;
        player.CastingUntilMs = future;
        player.CastAbortUntilMs = kit.Now.ToUnixTimeMilliseconds() - 1;

        var template = kit.Game.Skills.Find(ShieldStun) ?? throw new InvalidOperationException("stun missing");
        Assert.True(template.TryLevelData(1, out var data));
        Assert.True(kit.World.ApplyAbnormalFromSkill(template, data, player, force: true, attacker: player));

        Assert.Equal(0, player.CastingUntilMs);
    }

    static void KillPlayerWithIncomingDamage(NetTestKit kit, ZoneEntity attacker, ZoneEntity victim)
    {
        long now = kit.Now.ToUnixTimeMilliseconds();
        kit.World.ApplyNpcSkillDamageOnStep(attacker, victim, victim.MaxHp + victim.MaxCp + 10_000, now);
        Assert.True(victim.Dead);
    }

    static void AssertWindStrikeCastStartEconomyOnly(int mpAtCastStart, ZoneEntity player, long reuseNotBefore)
    {
        Assert.Equal(mpAtCastStart, player.CurMp);
        Assert.True(player.SkillReuseUntilMs.GetValueOrDefault(WindStrike) > reuseNotBefore);
    }

    [Fact]
    public async Task Caster_death_before_hit_aborts_cast_clears_state_and_fans_out_one_skill_canceled()
    {
        var (kit, session, player, rec) = await SetupWindStrikeDeathCastAsync();
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        int mobHpBefore = mob.CurHp;
        int mpBefore = player.CurMp;
        long reuseFloor = kit.Now.ToUnixTimeMilliseconds();
        var (_, hitDue) = await StartWindStrikeCastAsync(kit, session, player);
        int mpAtCastStart = player.CurMp;
        Assert.Equal(mpBefore - 2, mpAtCastStart);
        AssertWindStrikeCastStartEconomyOnly(mpAtCastStart, player, reuseFloor);
        Assert.True(hitDue > kit.Now.ToUnixTimeMilliseconds());
        rec.Calls.Clear();

        KillPlayerWithIncomingDamage(kit, mob, player);

        Assert.Null(player.PendingHit);
        Assert.Equal(0, player.CastingUntilMs);
        Assert.Equal(0, player.CastAbortUntilMs);
        Assert.Equal(0, player.Intent.PendingCastSkillId);
        Assert.Equal(0, player.Intent.PendingCastTargetId);
        Assert.Equal(0, player.Intent.PendingCastAtUnixMs);
        AssertWindStrikeCastStartEconomyOnly(mpAtCastStart, player, reuseFloor);
        Assert.Single(rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillCanceled)));

        kit.Now = DateTimeOffset.FromUnixTimeMilliseconds(hitDue + 50);
        kit.World.ResolvePendingHitNow(player);
        Assert.Equal(mobHpBefore, mob.CurHp);
    }

    [Fact]
    public async Task Revive_after_caster_death_before_hit_does_not_late_launch_or_spend_launch_costs()
    {
        var (kit, session, player, rec) = await SetupWindStrikeDeathCastAsync();
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        int mobHpBefore = mob.CurHp;
        int mpBefore = player.CurMp;
        long reuseFloor = kit.Now.ToUnixTimeMilliseconds();
        var (_, hitDue) = await StartWindStrikeCastAsync(kit, session, player);
        int mpAtCastStart = player.CurMp;
        Assert.Equal(mpBefore - 2, mpAtCastStart);
        AssertWindStrikeCastStartEconomyOnly(mpAtCastStart, player, reuseFloor);
        rec.Calls.Clear();

        KillPlayerWithIncomingDamage(kit, mob, player);
        Assert.Single(rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillCanceled)));

        Assert.Null(await kit.World.TryReviveAsync(session, DeathProtocol.ReviveToVillage, CancellationToken.None));
        Assert.False(player.Dead);
        int mpAfterDeath = player.CurMp;
        long reuseUntil = player.SkillReuseUntilMs.GetValueOrDefault(WindStrike);

        rec.Calls.Clear();
        kit.Now = DateTimeOffset.FromUnixTimeMilliseconds(hitDue + 5_000);
        kit.World.ResolvePendingHitNow(player);
        await kit.World.CompleteCastNowAsync(session);

        Assert.Equal(mobHpBefore, mob.CurHp);
        Assert.Null(player.PendingHit);
        Assert.Equal(0, player.CastingUntilMs);
        Assert.Equal(mpAfterDeath, player.CurMp);
        Assert.Equal(reuseUntil, player.SkillReuseUntilMs.GetValueOrDefault(WindStrike));
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillCanceled)));
    }

    [Fact]
    public async Task Target_death_before_hit_aborts_at_launch_with_one_cancel_and_cast_start_economy_only()
    {
        var (kit, session, player, rec) = await SetupWindStrikeDeathCastAsync();
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        mob.MaxHp = mob.CurHp = 30;
        int mpBefore = player.CurMp;
        long reuseFloor = kit.Now.ToUnixTimeMilliseconds();
        var (_, hitDue) = await StartWindStrikeCastAsync(kit, session, player);
        int mpAtCastStart = player.CurMp;
        Assert.Equal(mpBefore - 2, mpAtCastStart);
        AssertWindStrikeCastStartEconomyOnly(mpAtCastStart, player, reuseFloor);
        rec.Calls.Clear();

        kit.World.ApplyNpcDamageOnStep(player, mob, mob.MaxHp);
        Assert.True(mob.Dead);
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillCanceled)));

        Assert.True(hitDue > kit.Now.ToUnixTimeMilliseconds(), "launch check runs before hitTime");
        kit.World.ResolvePendingHitNow(player);

        Assert.Null(player.PendingHit);
        Assert.Equal(0, player.CastingUntilMs);
        Assert.Equal(0, player.CastAbortUntilMs);
        Assert.Equal(0, mob.CurHp);
        AssertWindStrikeCastStartEconomyOnly(mpAtCastStart, player, reuseFloor);
        Assert.Single(rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillCanceled)));
    }

    [Fact]
    public async Task Death_during_aftercast_still_clears_the_full_cast_and_fans_out_skill_canceled()
    {
        var (kit, session, player, rec) = await SetupFighterAftercastAsync();
        var (castEnd, hitDue) = await StartPowerStrikeCastAsync(kit, session, player);
        AdvanceToAftercast(kit, player, hitDue, castEnd);
        rec.Calls.Clear();

        kit.World.ApplyPlayerDeathOnStep(player, killerObjectId: 0);

        Assert.Equal(0, player.CastingUntilMs);
        Assert.True(player.Dead);
        Assert.NotEmpty(rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillCanceled)));
    }

    [Fact]
    public async Task Teleport_during_aftercast_still_clears_the_full_cast()
    {
        var kit = new NetTestKit(
            loadTestCombat: new LoadTestCombatSettings(enabled: false, teleportEnabled: true, accountPrefix: "net"),
            Map(NetTestKit.ElfX, NetTestKit.ElfY, NetTestKit.ElfZ),
            "targets");
        var (session, player) = await kit.EnterAsync(classId: HumanClasses.Fighter, level: 40);
        player.Inventory!.Equip(player.Inventory.Add(SquiresSword));
        player.KnownSkills[PowerStrike] = 1;
        player.CurMp = player.MaxMp = 5000;
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        kit.World.TeleportPlayer(session, mob.X - 10, mob.Y, mob.Z);
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, default));
        var (castEnd, hitDue) = await StartPowerStrikeCastAsync(kit, session, player);
        AdvanceToAftercast(kit, player, hitDue, castEnd);

        Assert.Null(kit.World.RunOnWorldThread(() =>
            kit.World.TryLoadTestTeleport(session, NetTestKit.ElfX + 50, NetTestKit.ElfY, NetTestKit.ElfZ)));

        Assert.Equal(0, player.CastingUntilMs);
    }

    [Fact]
    public async Task Logout_during_aftercast_still_clears_the_full_cast()
    {
        var (kit, session, player, _) = await SetupFighterAftercastAsync();
        var (castEnd, hitDue) = await StartPowerStrikeCastAsync(kit, session, player);
        AdvanceToAftercast(kit, player, hitDue, castEnd);

        await kit.World.LeaveAsync(session, default);

        Assert.Equal(0, player.CastingUntilMs);
    }

    [Fact]
    public void TargetCancelRequest_empty_payload_decodes_as_escape()
    {
        var empty = NetCodec.DecodeTargetCancelRequest(ReadOnlySpan<byte>.Empty);
        Assert.False(empty.Unselect);

        var escape = NetCodec.DecodeTargetCancelRequest(NetCodec.EncodeTargetCancelRequest(new TargetCancelRequestNetMsg()));
        Assert.False(escape.Unselect);

        var unselect = NetCodec.DecodeTargetCancelRequest(NetCodec.EncodeTargetCancelRequest(new TargetCancelRequestNetMsg { Unselect = true }));
        Assert.True(unselect.Unselect);
    }
}