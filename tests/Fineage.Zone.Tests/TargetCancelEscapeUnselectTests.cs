using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>BE-2 (#1426): <c>TargetCancelRequest</c> Escape vs Unselect and aftercast protection.</summary>
[Trait("Category", "Integration")]
public sealed class TargetCancelEscapeUnselectTests
{
    const int MobId = 9_300_001;
    const int DeathSpike = 1148;
    const int CursedBone = 2508;
    const int ShieldStun = 92;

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
        player.KnownSkills[DeathSpike] = 1;
        player.Inventory!.Add(CursedBone, 5);
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, default));
        return (kit, session, player, rec);
    }

    static async Task<(long CastEnd, long HitDue)> StartDeathSpikeCastAsync(NetTestKit kit, ZoneSession session, ZoneEntity player)
    {
        Assert.Null(await kit.World.TrySkillUseAsync(session, DeathSpike, MobId, default));
        Assert.NotNull(player.PendingHit);
        Assert.True(player.CastAbortUntilMs > kit.Now.ToUnixTimeMilliseconds());
        return (player.CastingUntilMs, player.PendingHit.DueUnixMs);
    }

    static long EnterAftercastWindow(NetTestKit kit, ZoneEntity player, long hitDue)
    {
        kit.Now = DateTimeOffset.FromUnixTimeMilliseconds(hitDue + 1);
        kit.World.ResolvePendingHitNow(player);
        Assert.Null(player.PendingHit);
        long now = kit.Now.ToUnixTimeMilliseconds();
        player.CastAbortUntilMs = now - 1;
        long castEnd = now + 3_000;
        player.CastingUntilMs = castEnd;
        return castEnd;
    }

    [Fact]
    public async Task Unselect_clears_target_but_never_aborts_an_active_cast()
    {
        var (kit, session, player, rec) = await SetupAsync();
        var (castEnd, _) = await StartDeathSpikeCastAsync(kit, session, player);
        rec.Calls.Clear();

        Assert.Null(await kit.World.TryCancelTargetAsync(session, unselect: true, default));

        Assert.NotNull(player.PendingHit);
        Assert.Equal(castEnd, player.CastingUntilMs);
        Assert.Equal(0, session.SelectedTargetId);
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillCanceled)));
        Assert.NotEmpty(rec.Of(nameof(IWorldEventPublisher.FanoutTargetUnselected)));
    }

    [Fact]
    public async Task Escape_before_hit_aborts_cast_and_keeps_target()
    {
        var (kit, session, player, rec) = await SetupAsync();
        await StartDeathSpikeCastAsync(kit, session, player);
        rec.Calls.Clear();

        Assert.Null(await kit.World.TryCancelTargetAsync(session, unselect: false, default));

        Assert.Null(player.PendingHit);
        Assert.Equal(0, player.CastingUntilMs);
        Assert.Equal(MobId, session.SelectedTargetId);
        Assert.NotEmpty(rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillCanceled)));
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutTargetUnselected)));
    }

    [Fact]
    public async Task Escape_after_hit_preserves_aftercast_but_can_drop_target()
    {
        var (kit, session, player, rec) = await SetupAsync();
        var (_, hitDue) = await StartDeathSpikeCastAsync(kit, session, player);
        long castEnd = EnterAftercastWindow(kit, player, hitDue);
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

    [Fact]
    public async Task Death_during_aftercast_still_clears_the_full_cast()
    {
        var (kit, session, player, _) = await SetupAsync();
        var (_, hitDue) = await StartDeathSpikeCastAsync(kit, session, player);
        EnterAftercastWindow(kit, player, hitDue);

        kit.World.ApplyPlayerDeathOnStep(player, killerObjectId: 0);

        Assert.Equal(0, player.CastingUntilMs);
        Assert.True(player.Dead);
    }

    [Fact]
    public async Task Teleport_during_aftercast_still_clears_the_full_cast()
    {
        var kit = new NetTestKit(
            loadTestCombat: new LoadTestCombatSettings(enabled: false, teleportEnabled: true, accountPrefix: "net"),
            Map(NetTestKit.ElfX, NetTestKit.ElfY, NetTestKit.ElfZ),
            "targets");
        var (session, player) = await kit.EnterAsync();
        player.KnownSkills[DeathSpike] = 1;
        player.Inventory!.Add(CursedBone, 5);
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, default));
        var (_, hitDue) = await StartDeathSpikeCastAsync(kit, session, player);
        EnterAftercastWindow(kit, player, hitDue);

        Assert.Null(kit.World.RunOnWorldThread(() =>
            kit.World.TryLoadTestTeleport(session, NetTestKit.ElfX + 50, NetTestKit.ElfY, NetTestKit.ElfZ)));

        Assert.Equal(0, player.CastingUntilMs);
    }

    [Fact]
    public async Task Logout_during_aftercast_still_clears_the_full_cast()
    {
        var (kit, session, player, _) = await SetupAsync();
        var (_, hitDue) = await StartDeathSpikeCastAsync(kit, session, player);
        EnterAftercastWindow(kit, player, hitDue);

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