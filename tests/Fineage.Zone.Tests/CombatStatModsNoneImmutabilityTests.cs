using Fineage.Game;
using Fineage.Zone.Combat;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class CombatStatModsNoneImmutabilityTests
{
    const int Lucky = 194;
    const int Might = 1068;

    [Fact]
    public async Task Lucky_only_player_then_might_leaves_None_immutable_and_second_player_unaffected()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (_, luckyOnly) = await kit.EnterAsync(classId: 0, level: 1);
        luckyOnly.KnownSkills[Lucky] = 1;
        int barePAtk = kit.World.PlayerStats(luckyOnly).PAtk;

        ZoneAbnormals.Apply(luckyOnly.Abnormals, Might, 3, 1200, kit.Now.ToUnixTimeMilliseconds(), 3);
        int buffed = kit.World.PlayerStats(luckyOnly).PAtk;

        Assert.True(CombatStatMods.None.IsEmpty);
        Assert.True(buffed > barePAtk);

        var (_, other) = await kit.EnterAsync(classId: 0, level: 1);
        Assert.Equal(kit.World.PlayerStats(other).PAtk, barePAtk);

        int stable = buffed;
        for (int i = 0; i < 10; i++)
            Assert.Equal(stable, kit.World.PlayerStats(luckyOnly).PAtk);
    }
}