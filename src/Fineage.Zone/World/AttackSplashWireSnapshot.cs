using System.Threading;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Combat;

namespace Fineage.Zone.World;

/// <summary>Builds the immutable <see cref="AttackMsg.SplashHits"/> wire snapshot at swing start.</summary>
internal sealed class AttackSplashWireSnapshot
{
    readonly AttackWireSettings _settings;
    int _truncationWarnCount;
    long _lastTruncationWarnTick;

    const int TruncationWarnMinIntervalMs = 60_000;

    internal AttackSplashWireSnapshot(AttackWireSettings settings) =>
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));

    public AttackSplashHit[]? FromPendingHits(IReadOnlyList<PendingMeleeHit> splash, int primaryTargetId)
    {
        if (!_settings.EnableExtendedAttackSplash || splash.Count == 0)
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

    void MaybeWarnTruncation(int fromCount, int cap)
    {
        long now = Environment.TickCount64;
        int seen = Interlocked.Increment(ref _truncationWarnCount);
        if (seen > 1 && now - Volatile.Read(ref _lastTruncationWarnTick) < TruncationWarnMinIntervalMs)
            return;
        Volatile.Write(ref _lastTruncationWarnTick, now);
        ZoneLog.Warn(
            $"polearm splash wire tail truncated from {fromCount} to {cap} rows (targets still take damage)");
    }
}