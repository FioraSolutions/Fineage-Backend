using Fineage.Game.Services;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Punishment;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>Return (1050) and the shared <c>Escape</c> skill-effect path (#1396).</summary>
public sealed class ReturnSkillTests
{
    const int Return = 1050;

    static NetBridgeRecorder Recorder(NetTestKit kit)
    {
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        return rec;
    }

    [Fact]
    public void Escape_effect_row_is_catalogued_for_return()
    {
        var effects = Fineage.Zone.Combat.SkillEffectCatalog.LoadDefault();
        Assert.True(effects.TryEscape(Return, out var row));
        Assert.Equal("TOWN", row.ReadExtra("escapeType"), ignoreCase: true);
    }

    [Fact]
    public async Task Return_lv2_cast_teleports_to_nearest_town_at_hit_time()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var rec = Recorder(kit);
        var (session, player) = await kit.EnterAsync(classId: 18);
        player.KnownSkills[Return] = 2;
        player.CurMp = 500;
        int beforeX = player.X, beforeY = player.Y;

        Assert.Null(await kit.World.TrySkillUseAsync(session, Return, 0, CancellationToken.None));

        Assert.Equal((beforeX, beforeY), (player.X, player.Y));
        var cast = Assert.IsType<MagicSkillUseMsg>(
            Assert.Single(rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillUse)))[1]);
        Assert.Equal(Return, cast.SkillId);
        Assert.InRange(cast.HitTimeMs, 1_000, 25_000);

        await kit.World.CompleteCastNowAsync(session);

        var regions = MapRegionCatalog.LoadDefault();
        var rules = kit.World.ZoneRules.Query(beforeX, beforeY, player.Z, player.Race);
        var town = !string.IsNullOrEmpty(rules.RespawnPoint)
            ? regions.ByName(rules.RespawnPoint) ?? regions.At(beforeX, beforeY) ?? regions.Fallback
            : regions.At(beforeX, beforeY) ?? regions.Fallback;
        Assert.Contains(town.RespawnPoints, pt =>
            !pt.IsChaotic && pt.Kind == "normal" && pt.X == player.X && pt.Y == player.Y && pt.Z == player.Z);
        Assert.NotEmpty(rec.Of(nameof(IWorldEventPublisher.FanoutTeleportToLocation)));
        Assert.NotEmpty(rec.Of(nameof(IWorldEventPublisher.FanoutUserInfo)));
    }

    [Fact]
    public async Task Return_refuses_when_mp_is_too_low()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync(classId: 18);
        player.KnownSkills[Return] = 2;
        player.CurMp = 1;

        Assert.Equal(SkillProtocol.Mp, await kit.World.TrySkillUseAsync(session, Return, 0, CancellationToken.None));
    }

    [Fact]
    public async Task Return_cast_interrupted_by_damage_does_not_teleport()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var rec = Recorder(kit);
        var (session, player) = await kit.EnterAsync(classId: 18);
        player.KnownSkills[Return] = 2;
        player.CurMp = 500;
        player.CurHp = player.MaxHp = 50_000;
        int beforeX = player.X, beforeY = player.Y;

        Assert.Null(await kit.World.TrySkillUseAsync(session, Return, 0, CancellationToken.None));
        kit.World.ApplyPlayerHitOnStep(player, 40_000);
        await kit.World.CompleteCastNowAsync(session);

        Assert.Equal((beforeX, beforeY), (player.X, player.Y));
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutTeleportToLocation)));
    }

    [Fact]
    public async Task Return_refuses_in_festival_arena_via_canescape()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync(classId: 18);
        player.KnownSkills[Return] = 2;
        player.CurMp = 500;
        PlayerZoneChecks.RegisterFestivalParticipation(kit.World, player.ObjectId, inside: true);

        Assert.Equal(SkillProtocol.UnsuitableTerms,
            await kit.World.TrySkillUseAsync(session, Return, 0, CancellationToken.None));
    }

    [Fact]
    public async Task Skill_use_command_through_simulation_thread_teleports_on_complete_cast()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, simulationSeed: 42);
        var rec = Recorder(kit);
        var (session, player) = await kit.EnterAsync(classId: 18);
        using var shutdown = new CancellationTokenSource();
        kit.World.StartSimulation(shutdown.Token);
        try
        {
            await Task.Delay(30);
            player.KnownSkills[Return] = 2;
            player.CurMp = 500;
            int beforeX = player.X, beforeY = player.Y;

            var skillTask = kit.World.ExecuteAsync(session, new SkillUseCommand(Return, 0, CtrlPressed: false),
                CancellationToken.None);
            await Task.WhenAny(skillTask, Task.Delay(TimeSpan.FromMilliseconds(200)));
            Assert.Null(await skillTask);

            await SpinUntilAsync(() => player.PendingHit != null, TimeSpan.FromSeconds(5));
            await kit.World.CompleteCastNowAsync(session);

            Assert.NotEqual((beforeX, beforeY), (player.X, player.Y));
            Assert.NotEmpty(rec.Of(nameof(IWorldEventPublisher.FanoutTeleportToLocation)));
        }
        finally
        {
            await shutdown.CancelAsync();
        }
    }

    static async Task SpinUntilAsync(Func<bool> predicate, TimeSpan timeout)
    {
        long deadline = Environment.TickCount64 + (long)timeout.TotalMilliseconds;
        while (Environment.TickCount64 < deadline)
        {
            if (predicate())
                return;
            await Task.Delay(10);
        }

        Assert.True(predicate(), "condition was not met before timeout");
    }
}