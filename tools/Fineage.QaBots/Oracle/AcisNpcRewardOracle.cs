namespace Fineage.QaBots.Oracle;

public readonly record struct AcisKillRewardExpectation(long Exp, int Sp, int NpcLevel, long BaseExp, int BaseSp);

/// <summary>
/// Expected solo kill XP/SP from aCis npc templates + <see cref="PinnedAcisKillRewardFormulas"/> and configured server rates.
/// Rates are folded into the reward before level-gap math (<c>L2Npc.getExpReward</c>), matching vendored aCis 382.
/// </summary>
public sealed class AcisNpcRewardOracle
{
    readonly AcisNpcXmlIndex _npcs;
    readonly double _rateXp;
    readonly double _rateSp;

    public AcisNpcRewardOracle(string repoRoot, double rateXp = 1.0d, double rateSp = 1.0d)
    {
        _npcs = new AcisNpcXmlIndex(repoRoot);
        _rateXp = rateXp;
        _rateSp = rateSp;
    }

    public AcisKillRewardExpectation SoloKill(int npcId, int playerLevel, long damageDealt, long totalDamage)
    {
        var mob = _npcs.Require(npcId);
        long ratedExp = _rateXp == 1.0d ? mob.Exp : (long)(int)(mob.Exp * _rateXp);
        int ratedSp = _rateSp == 1.0d ? mob.Sp : (int)(mob.Sp * _rateSp);
        int levelDiff = playerLevel - mob.Level;
        var (baseExp, baseSp) = PinnedAcisKillRewardFormulas.CalculateExpAndSp(
            levelDiff,
            (int)Math.Min(int.MaxValue, damageDealt),
            totalDamage,
            ratedExp,
            ratedSp);
        return new AcisKillRewardExpectation(baseExp, baseSp, mob.Level, ratedExp, ratedSp);
    }

    public bool MatchesObservedKillReward(
        int npcId,
        int playerLevel,
        long damageDealt,
        long totalDamage,
        long observedExp,
        int observedSp,
        out string? mismatch)
    {
        var expected = SoloKill(npcId, playerLevel, damageDealt, totalDamage);
        if (expected.Exp == observedExp && expected.Sp == observedSp)
        {
            mismatch = null;
            return true;
        }

        mismatch =
            $"npc {npcId} lvl {expected.NpcLevel}, player {playerLevel}, damage {damageDealt}/{totalDamage}: " +
            $"expected xp/sp {expected.Exp}/{expected.Sp} (aCis rated template {expected.BaseExp}/{expected.BaseSp}, rate xp={_rateXp} sp={_rateSp}), " +
            $"observed {observedExp}/{observedSp}";
        return false;
    }
}