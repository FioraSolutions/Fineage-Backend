using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Combat;

namespace Fineage.Zone.World;

/// <summary>Builds the immutable <see cref="AttackMsg.SplashHits"/> wire snapshot at swing start.</summary>
internal static class AttackSplashWireSnapshot
{
    public static AttackSplashHit[]? FromPendingHits(IReadOnlyList<PendingMeleeHit> splash, int primaryTargetId)
    {
        if (!ZoneCombatSettings.EnableExtendedAttackSplash || splash.Count == 0)
            return null;

        var rows = new List<AttackSplashHit>(splash.Count);
        foreach (PendingMeleeHit hit in splash)
        {
            if (hit.TargetId <= 0 || hit.TargetId == primaryTargetId)
                continue;
            rows.Add(new AttackSplashHit(hit.TargetId, hit.Damage, hit.Flags));
        }

        if (rows.Count == 0)
            return null;

        int cap = AttackWire.MaxExtendedExtraHitCount;
        if (rows.Count > cap)
        {
            ZoneLog.Warn(
                $"polearm splash wire tail truncated from {rows.Count} to {cap} rows (targets still take damage); " +
                $"set {ZoneCombatSettings.EnableExtendedAttackSplashVariable}=true only when clients support extended Attack");
            rows = rows.GetRange(0, cap);
        }

        return rows.ToArray();
    }
}