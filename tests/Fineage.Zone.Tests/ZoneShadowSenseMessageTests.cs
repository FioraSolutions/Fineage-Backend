using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>aCis <c>GameTimeTaskManager</c> + <c>EnterWorld</c> Shadow Sense (294) system messages 1131/1132.</summary>
public sealed class ZoneShadowSenseMessageTests
{
    const int ShadowSense = ZoneWorld.ShadowSenseSkillId;
    const int DarkElfFighter = 31;

    static List<SystemMessageMsg> SystemMessages(NetBridgeRecorder rec) =>
        rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage))
            .Select(args => (SystemMessageMsg)args[1])
            .ToList();

    static SystemMessageMsg? LastShadowSenseMessage(NetBridgeRecorder rec) =>
        SystemMessages(rec).LastOrDefault(m =>
            m.Id is ZoneWorld.SysMsgNightShadowSenseApplies or ZoneWorld.SysMsgDayShadowSenseDisappears);

    [Fact]
    public async Task Day_to_night_transition_sends_1131_for_shadow_sense_holder()
    {
        long refMs = 1_700_000_000_000L;
        var gameTime = new ZoneGameTime(refMs);
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, gameTime: gameTime);
        var rec = kit.Record();
        kit.Now = DateTimeOffset.FromUnixTimeMilliseconds(refMs + ZoneGameTime.MillisPerIgDay * 10 / 24);
        var (_, player) = await kit.EnterAsync(classId: DarkElfFighter, race: 2, level: 40);
        player.KnownSkills[ShadowSense] = 1;
        kit.World.StepSimulationWithoutEconomyWait();
        rec.Calls.Clear();

        kit.AdvanceToTickCovering(refMs + ZoneGameTime.MillisPerIgDay * 2 / 24);
        kit.World.StepSimulationWithoutEconomyWait();

        var msg = LastShadowSenseMessage(rec);
        Assert.NotNull(msg);
        Assert.Equal(ZoneWorld.SysMsgNightShadowSenseApplies, msg.Id);
        Assert.Equal(["Shadow Sense"], msg.Params);
    }

    [Fact]
    public async Task Night_to_day_transition_sends_1132_for_shadow_sense_holder()
    {
        long refMs = 1_700_000_000_000L;
        var gameTime = new ZoneGameTime(refMs);
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, gameTime: gameTime);
        var rec = kit.Record();
        kit.Now = DateTimeOffset.FromUnixTimeMilliseconds(refMs + ZoneGameTime.MillisPerIgDay * 2 / 24);
        var (_, player) = await kit.EnterAsync(classId: DarkElfFighter, race: 2, level: 40);
        player.KnownSkills[ShadowSense] = 1;
        kit.World.StepSimulationWithoutEconomyWait();
        rec.Calls.Clear();

        kit.AdvanceToTickCovering(refMs + ZoneGameTime.MillisPerIgDay * 10 / 24);
        kit.World.StepSimulationWithoutEconomyWait();

        var msg = LastShadowSenseMessage(rec);
        Assert.NotNull(msg);
        Assert.Equal(ZoneWorld.SysMsgDayShadowSenseDisappears, msg.Id);
        Assert.Equal(["Shadow Sense"], msg.Params);
    }

    [Fact]
    public async Task Night_flip_without_shadow_sense_emits_no_1131_or_1132()
    {
        long refMs = 1_700_000_000_000L;
        var gameTime = new ZoneGameTime(refMs);
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, gameTime: gameTime);
        var rec = kit.Record();
        kit.Now = DateTimeOffset.FromUnixTimeMilliseconds(refMs + ZoneGameTime.MillisPerIgDay * 10 / 24);
        await kit.EnterAsync(classId: DarkElfFighter, race: 2, level: 40);
        kit.World.StepSimulationWithoutEconomyWait();
        rec.Calls.Clear();

        kit.AdvanceToTickCovering(refMs + ZoneGameTime.MillisPerIgDay * 2 / 24);
        kit.World.StepSimulationWithoutEconomyWait();

        Assert.Null(LastShadowSenseMessage(rec));
    }

    [Fact]
    public async Task Dark_elf_login_at_night_with_shadow_sense_sends_1131()
    {
        long refMs = 1_700_000_000_000L;
        long nightMs = refMs + ZoneGameTime.MillisPerIgDay * 2 / 24;
        var gameTime = new ZoneGameTime(refMs);
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, gameTime: gameTime);
        var rec = kit.Record();
        kit.Now = DateTimeOffset.FromUnixTimeMilliseconds(nightMs);
        var (session, player) = await kit.EnterAsync(classId: DarkElfFighter, race: 2, level: 40);
        player.KnownSkills[ShadowSense] = 1;
        rec.Calls.Clear();

        kit.World.NetEnterWorldTutorial(session);
        kit.World.StepSimulationWithoutEconomyWait();

        var msg = LastShadowSenseMessage(rec);
        Assert.NotNull(msg);
        Assert.Equal(ZoneWorld.SysMsgNightShadowSenseApplies, msg.Id);
        Assert.Equal(["Shadow Sense"], msg.Params);
    }

    [Fact]
    public async Task Dark_elf_login_by_day_with_shadow_sense_sends_1132()
    {
        long refMs = 1_700_000_000_000L;
        long dayMs = refMs + ZoneGameTime.MillisPerIgDay * 10 / 24;
        var gameTime = new ZoneGameTime(refMs);
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, gameTime: gameTime);
        var rec = kit.Record();
        kit.Now = DateTimeOffset.FromUnixTimeMilliseconds(dayMs);
        var (session, player) = await kit.EnterAsync(classId: DarkElfFighter, race: 2, level: 40);
        player.KnownSkills[ShadowSense] = 1;
        rec.Calls.Clear();

        kit.World.NetEnterWorldTutorial(session);
        kit.World.StepSimulationWithoutEconomyWait();

        var msg = LastShadowSenseMessage(rec);
        Assert.NotNull(msg);
        Assert.Equal(ZoneWorld.SysMsgDayShadowSenseDisappears, msg.Id);
    }

    [Fact]
    public async Task Non_dark_elf_with_shadow_sense_on_enter_sends_no_message()
    {
        long refMs = 1_700_000_000_000L;
        long nightMs = refMs + ZoneGameTime.MillisPerIgDay * 2 / 24;
        var gameTime = new ZoneGameTime(refMs);
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, gameTime: gameTime);
        var rec = kit.Record();
        kit.Now = DateTimeOffset.FromUnixTimeMilliseconds(nightMs);
        var (session, player) = await kit.EnterAsync(classId: 0, race: 0, level: 40);
        player.KnownSkills[ShadowSense] = 1;
        rec.Calls.Clear();

        kit.World.NetEnterWorldTutorial(session);
        kit.World.StepSimulationWithoutEconomyWait();

        Assert.Null(LastShadowSenseMessage(rec));
    }
}