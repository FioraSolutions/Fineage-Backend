using System.Threading;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Combat;

namespace Fineage.Zone.World;

/// <summary>Builds the immutable <see cref="AttackMsg.SplashHits"/> wire snapshot at swing start.</summary>
internal static class AttackSplashWireSnapshot
{
    static int _truncationWarnCount;
    static long _lastTruncationWarnTick;

    const int TruncationWarnMinIntervalMs = 60_000;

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
            MaybeWarnTruncation(rows.Count, cap);
            rows = rows.GetRange(0, cap);
        }

        return rows.ToArray();
    }

    static void MaybeWarnTruncation(int fromCount, int cap)
    {
        long now = Environment.TickCount64;
        int seen = Interlocked.Increment(ref _truncationWarnCount);
        if (seen > 1 && now - Volatile.Read(ref _lastTruncationWarnTick) < TruncationWarnMinIntervalMs)
            return;
        Volatile.Write(ref _lastTruncationWarnTick, now);
        ZoneLog.Warn(
            $"polearm splash wire tail truncated from {fromCount} to {cap} rows (targets still take damage)");
    }

    internal static void ResetTruncationWarnForTests()
    {
        Interlocked.Exchange(ref _truncationWarnCount, 0);
        Volatile.Write(ref _lastTruncationWarnTick, 0);
    }
}