using Fineage.Game;
using Fineage.Zone.Combat;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class AcisCalcLethalHitTests
{
    sealed class Seq(int value) : Random
    {
        public override int Next(int maxValue) => Math.Clamp(value, 0, maxValue - 1);
    }

    [Fact]
    public void Skill_321_level_10_delta_branch_and_lethal2_before_lethal1()
    {
        // aCis skill 321 lv10: magicLvl 74, lethal1=4, lethal2=1; attacker/target both 74 → delta >= -3.
        int magic = 74;
        int atk = 74;
        int tgt = 74;
        double halfChance = ZoneCombat.CalcAcisLethalChance(4, magic, atk, tgt, CombatStatMods.None);
        double fullChance = ZoneCombat.CalcAcisLethalChance(1, magic, atk, tgt, CombatStatMods.None);
        Assert.Equal(40, halfChance, 3);
        Assert.Equal(10, fullChance, 3);

        // Roll 9 < fullChance 10 → full even though half would also pass at same roll.
        Assert.Equal(ZoneCombat.LethalOutcome.Full,
            ZoneCombat.RollAcisLethalHit(new Seq(9), lethal1: 4, lethal2: 1, magic, atk, tgt, CombatStatMods.None,
                blocked: false));

        // Full band missed (roll 10), half roll 35 < 40 → half.
        Assert.Equal(ZoneCombat.LethalOutcome.Half,
            ZoneCombat.RollAcisLethalHit(new ScriptedLethal(10, 35), lethal1: 4, lethal2: 1, magic, atk, tgt,
                CombatStatMods.None, blocked: false));
    }

    [Fact]
    public void CalcAcisLethalChance_magic_level_delta_branches()
    {
        int magic = 40;
        int atk = 40;
        // delta = 40 - 1 - 37 = 2 >= -3
        Assert.Equal(4 * (40.0 / 37) * 10,
            ZoneCombat.CalcAcisLethalChance(4, magic, atk, 37, CombatStatMods.None), 3);
        // delta = 40 - 1 - 46 = -7 ∈ [-9,-3)
        Assert.Equal(-3.0 * (4.0 / -7) * 10,
            ZoneCombat.CalcAcisLethalChance(4, magic, atk, 46, CombatStatMods.None), 3);
        // delta = 40 - 1 - 52 = -13 → baseLethal/15
        Assert.Equal(4.0 / 15.0 * 10,
            ZoneCombat.CalcAcisLethalChance(4, magic, atk, 52, CombatStatMods.None), 3);
    }

    [Fact]
    public void Acis_lethal_immunity_blocks_before_roll()
    {
        Assert.Equal(ZoneCombat.LethalOutcome.None,
            ZoneCombat.RollAcisLethalHit(new Seq(0), 5, 2, 76, 76, 40, CombatStatMods.None, blocked: true));
        Assert.True(ZoneCombat.AcisLethalBlocked(raidRelated: true, isDoor: false, npcId: 0));
        Assert.True(ZoneCombat.AcisLethalBlocked(raidRelated: false, isDoor: true, npcId: 0));
        Assert.True(ZoneCombat.AcisLethalBlocked(raidRelated: false, isDoor: false, npcId: 22215));
        Assert.False(ZoneCombat.AcisLethalBlocked(raidRelated: false, isDoor: false, npcId: 20001));
    }

    sealed class ScriptedLethal(params int[] rolls) : Random
    {
        int _i;
        public override int Next(int maxValue) => Math.Clamp(rolls[_i++ % rolls.Length], 0, maxValue - 1);
    }
}