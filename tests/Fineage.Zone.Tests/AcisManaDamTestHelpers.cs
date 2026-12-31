using Fineage.Game;
using Fineage.Zone.Combat;
using Fineage.Zone.World;

namespace Fineage.Zone.Tests;

/// <summary>aCis <c>Formulas.calcManaDam</c> expectations for zone integration tests (MANADAM skills).</summary>
static class AcisManaDamTestHelpers
{
    public static (int CastMpCost, int BurnMp) ManaBurnCosts(
        ZoneWorld world,
        ZoneEntity caster,
        ZoneEntity drainTarget,
        GameData game,
        int skillId,
        int level = 1)
    {
        var tpl = game.Skills.Require(skillId);
        if (!tpl.TryLevelData(level, out var lv))
            return (0, 0);
        int cast = lv.MpConsume + lv.MpInitialConsume;
        int mpAfterCast = Math.Max(0, caster.CurMp - cast);
        int burned = ManaDamDrain(
            world, caster, drainTarget, lv.Power, caster.SpiritshotCharge, capCurMp: mpAfterCast);
        return (cast, burned);
    }

    public static int ManaDamDrain(
        ZoneWorld world,
        ZoneEntity caster,
        ZoneEntity target,
        double skillPower,
        int spiritshotCharge,
        int? capCurMp = null)
    {
        double mAtk = caster.Kind == ZoneEntityKind.Player
            ? world.PlayerStats(caster).MAtkPrecise
            : world.PlayerStatMods(caster).Apply(CombatStat.MAtk, Math.Max(1d, caster.MAtk));
        double mDef = target.Kind == ZoneEntityKind.Player
            ? Math.Max(1d, world.PlayerStats(target).MDef)
            : world.PlayerStatMods(target).Apply(
                CombatStat.MDef,
                target.MDef > 0 ? target.MDef : Math.Max(1, target.Level) * 30d);
        double damage = ZoneCombat.CalcAcisManaDam(
            mAtk, mDef, Math.Max(1, target.MaxMp), skillPower, spiritshotCharge);
        int cap = capCurMp ?? target.CurMp;
        if (damage <= 0 || cap <= 0)
            return 0;
        return (int)Math.Min(cap, damage);
    }
}