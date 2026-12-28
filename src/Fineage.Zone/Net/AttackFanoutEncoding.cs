using System.Diagnostics;
using Fineage.Net.Contract;
using Fineage.Protocol;

namespace Fineage.Zone.Net;

/// <summary>Maps <see cref="AttackMsg"/> to <see cref="AttackStateMsg.ExtraHits"/> for wire encode.</summary>
internal static class AttackFanoutEncoding
{
    public static AttackHitNet[] BuildExtraHits(AttackMsg attack)
    {
        if (!ZoneCombatSettings.EnableExtendedAttackSplash)
            return BuildLegacyDualExtraHits(attack.SecondHit);

        if (attack.SplashHits is { Length: > 0 } splash)
            return BuildExtendedExtraHits(attack, splash);

        return BuildLegacyDualExtraHits(attack.SecondHit);
    }

    static AttackHitNet[] BuildLegacyDualExtraHits((int Damage, byte Flags)? secondHit)
    {
        if (secondHit is not { } second)
            return [];
        return [new AttackHitNet { Damage = second.Damage, Flags = second.Flags }];
    }

    static AttackHitNet[] BuildExtendedExtraHits(AttackMsg attack, AttackSplashHit[] splash)
    {
        var rows = new List<AttackHitNet>(splash.Length + 1);
        if (attack.SecondHit is { } dual)
        {
            Debug.Assert(
                attack.SplashHits is { Length: > 0 },
                "AttackMsg carried SecondHit and SplashHits; emitting both on the extended tail");
            rows.Add(new AttackHitNet
            {
                TargetObjectId = attack.TargetObjectId,
                Damage = dual.Damage,
                Flags = dual.Flags
            });
        }

        foreach (var hit in splash)
        {
            if (hit.TargetObjectId <= 0 || hit.TargetObjectId == attack.TargetObjectId)
                continue;
            rows.Add(new AttackHitNet
            {
                TargetObjectId = hit.TargetObjectId,
                Damage = hit.Damage,
                Flags = hit.Flags
            });
        }

        int count = AttackWire.ClampExtraHitCount(rows.Count, extended: true);
        if (count >= rows.Count)
            return rows.ToArray();
        return rows.GetRange(0, count).ToArray();
    }
}