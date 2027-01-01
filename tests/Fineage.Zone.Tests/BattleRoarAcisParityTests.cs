using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>aCis <c>HealPercent</c> + <c>BUFF</c> combo parity for Battle Roar (#1621 PR B).</summary>
[Trait("Category", "Fast")]
public sealed class BattleRoarAcisParityTests
{
    const int BattleRoar = 121;

    [Fact]
    public async Task Heal_percent_uses_max_hp_after_max_hp_buff_applies()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync(classId: 0, level: 40);
        player.KnownSkills[BattleRoar] = 6;
        kit.World.RefreshPlayerMaxima(player, fanout: false);
        int baseMax = player.MaxHp;
        player.CurHp = baseMax / 2;

        Assert.Null(await kit.World.TrySkillUseAsync(session, BattleRoar, player.ObjectId, CancellationToken.None));
        kit.World.ResolvePendingHitNow(player);

        Assert.True(player.MaxHp > baseMax);
        int gained = player.CurHp - baseMax / 2;
        int expectAtNewMax = (int)(player.MaxHp * 35 / 100.0);
        int expectAtOldMax = (int)(baseMax * 35 / 100.0);
        Assert.InRange(gained, expectAtNewMax - 2, expectAtNewMax + 2);
        Assert.True(gained > expectAtOldMax);
    }

    [Fact]
    public async Task Max_hp_buff_expiry_clamps_current_hp()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (_, player) = await kit.EnterAsync(classId: 0, level: 40);
        var template = kit.Game.Skills.Require(BattleRoar);
        Assert.True(template.TryLevelData(6, out var levelData));

        kit.World.RefreshPlayerMaxima(player, fanout: false);
        int baseMax = player.MaxHp;
        Assert.True(kit.World.ApplyAbnormalFromSkill(template, levelData, player, force: true, durationSeconds: 1));
        kit.World.RefreshPlayerMaxima(player, fanout: false);
        Assert.True(player.MaxHp > baseMax);
        player.CurHp = player.MaxHp;

        kit.Now = kit.Now.AddSeconds(2);
        await kit.World.RunAbnormalTickAsync(CancellationToken.None);

        Assert.True(player.MaxHp <= baseMax + 2);
        Assert.True(player.CurHp <= player.MaxHp);
    }
}