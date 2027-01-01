using Fineage.Game;
using Fineage.Net.Contract;
using Fineage.Zone.Combat;

namespace Fineage.Zone.World;

/// <summary>
/// Owner-facing summon/pet combat stats for <see cref="SummonInfoNetMsg"/> and combat — one StatMods fold
/// (pinned aCis <c>PetInfo</c> / <c>getPAtk(null)</c>…<c>getStat().getMoveSpeed()</c>).
/// </summary>
public sealed partial class ZoneWorld
{
    internal readonly record struct SummonOwnerCombatSheet(
        int PAtk,
        int PDef,
        int MAtk,
        int MDef,
        int Accuracy,
        int Evasion,
        int Critical,
        int PAtkSpd,
        int CastSpd,
        int RunSpeed);

    internal SummonOwnerCombatSheet BuildSummonOwnerCombatSheet(ZoneEntity s)
    {
        var mods = StatMods(s);
        double mAtkBase = Math.Max(1d, s.MAtk);
        double mDefBase = s.MDef > 0 ? s.MDef : Math.Max(1, s.Level) * 30d;
        return new SummonOwnerCombatSheet(
            (int)Math.Round(mods.Apply(CombatStat.PAtk, s.PAtk)),
            (int)Math.Round(NpcPDef(s)),
            (int)Math.Round(mods.Apply(CombatStat.MAtk, mAtkBase)),
            (int)Math.Round(mods.Apply(CombatStat.MDef, mDefBase)),
            (int)Math.Round(NpcAccuracy(s)),
            (int)Math.Round(NpcEvasion(s)),
            NpcCritPermille(s) / 10,
            NpcPAtkSpd(s),
            NpcMAtkSpd(s),
            (int)MoveSpeedOf(s));
    }

    static void ApplySummonOwnerCombatSheet(SummonInfoNetMsg info, SummonOwnerCombatSheet sheet)
    {
        info.PAtk = sheet.PAtk;
        info.PDef = sheet.PDef;
        info.MAtk = sheet.MAtk;
        info.MDef = sheet.MDef;
        info.Accuracy = sheet.Accuracy;
        info.Evasion = sheet.Evasion;
        info.Critical = sheet.Critical;
        info.PAtkSpd = sheet.PAtkSpd;
        info.CastSpd = sheet.CastSpd;
        info.RunSpeed = sheet.RunSpeed;
    }
}