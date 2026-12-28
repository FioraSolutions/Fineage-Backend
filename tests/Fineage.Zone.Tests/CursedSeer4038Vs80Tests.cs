using Fineage.Zone.Npcs;
using Fineage.Zone.Spawns;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>Cursed Seer debuff pulse (4038 Decrease Atk.Speed) must roll land rate vs high-level targets.</summary>
public sealed class CursedSeer4038Vs80Tests
{
    sealed class NeverLandCombatRandom : Random
    {
        public override int Next(int maxValue) => maxValue > 0 ? maxValue - 1 : 0;
        public override int Next(int minValue, int maxValue) => maxValue > minValue ? maxValue - 1 : minValue;
    }

    [Fact]
    public async Task Debuff_4038_rolls_land_rate_and_can_resist_on_high_rng()
    {
        var kit = new NetTestKit(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            SpawnCatalog.LoadDefault(),
            "elven_starting",
            combatRandom: new NeverLandCombatRandom());
        var mob = kit.World.FirstAttackableNpc()!;
        var (_, player) = await kit.EnterAsync(classId: 0, race: 0, x: mob.X + 10, y: mob.Y, z: mob.Z);
        player.Level = 80;

        var skill = new NpcAiSupportSkill(4038, 1, ReuseDelayMs: 8000, Mp: 13, MpInitial: 0,
            AbnormalTimeSeconds: 30, AbnormalLevel: 1, Slot: "ATTACK_TIME_UP");
        mob.CurMp = mob.MaxMp;

        Assert.True(kit.World.CastNpcSupport(mob, player, skill, "debuff"));
        kit.AdvanceToTickCovering(kit.Now.ToUnixTimeMilliseconds() + 10_000);
        await kit.World.RunCombatTickAsync(CancellationToken.None);
        Assert.DoesNotContain(player.Abnormals, a => a.Id == 4038);
    }

    [Fact]
    public async Task Debuff_4038_lands_when_combat_rng_favors_success()
    {
        var kit = new NetTestKit(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            SpawnCatalog.LoadDefault(),
            "elven_starting",
            combatRandom: new AlwaysLandCombatRandom());
        var mob = kit.World.FirstAttackableNpc()!;
        var (_, player) = await kit.EnterAsync(classId: 0, race: 0, x: mob.X + 10, y: mob.Y, z: mob.Z);
        player.Level = 80;

        var skill = new NpcAiSupportSkill(4038, 1, ReuseDelayMs: 8000, Mp: 13, MpInitial: 0,
            AbnormalTimeSeconds: 30, AbnormalLevel: 1, Slot: "ATTACK_TIME_UP");
        mob.CurMp = mob.MaxMp;

        Assert.True(kit.World.CastNpcSupport(mob, player, skill, "debuff"));
        kit.AdvanceToTickCovering(kit.Now.ToUnixTimeMilliseconds() + 10_000);
        await kit.World.RunCombatTickAsync(CancellationToken.None);
        Assert.Contains(player.Abnormals, a => a.Id == 4038);
    }

    sealed class AlwaysLandCombatRandom : Random
    {
        public override int Next(int maxValue) => 0;
        public override int Next(int minValue, int maxValue) => minValue;
    }
}