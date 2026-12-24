namespace Fineage.Protocol;

/// <summary>
/// Shared rules for coalescing <see cref="StatusUpdateMsg"/> frames (world fan-out batch and per-connection mailbox).
/// HP must not roll back when a newer CurHp was already emitted for the same subject; <see cref="StatusUpdateMsg.HpIsSkillCost"/>
/// must not be OR-combined — incompatible HP semantics keep separate frames.
/// </summary>
public static class StatusUpdateMerge
{
    /// <summary>Latest CurHp published for a subject in the current coalescing scope (batch step or mailbox).</summary>
    public readonly record struct AuthoritativeHp(int CurHp, bool HpIsSkillCost);

    public static bool TryGetCurHp(StatusUpdateMsg status, out int curHp)
    {
        int index = Array.IndexOf(status.AttributeIds, InterludeStatus.CurHp);
        if (index < 0)
        {
            curHp = 0;
            return false;
        }

        curHp = status.Values[index];
        return true;
    }

    /// <summary>Records CurHp from <paramref name="status"/> when present.</summary>
    public static void NotePublished(StatusUpdateMsg status, Dictionary<int, AuthoritativeHp> latestHpBySubject)
    {
        if (!TryGetCurHp(status, out int curHp))
            return;
        latestHpBySubject[status.ObjectId] = new AuthoritativeHp(curHp, status.HpIsSkillCost);
    }

    public static AuthoritativeHp? TryGetLatest(int subjectObjectId, Dictionary<int, AuthoritativeHp> latestHpBySubject) =>
        latestHpBySubject.TryGetValue(subjectObjectId, out AuthoritativeHp hp) ? hp : null;

    /// <summary>
    /// Merges attribute subsets. Returns false when both sides carry CurHp with different
    /// <see cref="StatusUpdateMsg.HpIsSkillCost"/> (hit reaction vs skill cost must stay distinct).
    /// </summary>
    public static bool TryMerge(
        StatusUpdateMsg superseded,
        StatusUpdateMsg latest,
        AuthoritativeHp? authoritativeBeforeLatest,
        out StatusUpdateMsg merged)
    {
        bool supersededHasHp = TryGetCurHp(superseded, out int supersededHp);
        bool latestHasHp = TryGetCurHp(latest, out _);
        if (supersededHasHp && latestHasHp && superseded.HpIsSkillCost != latest.HpIsSkillCost)
        {
            merged = default!;
            return false;
        }

        var ids = new List<int>(superseded.AttributeIds.Length + latest.AttributeIds.Length);
        var values = new List<int>(ids.Capacity);
        for (int i = 0; i < superseded.AttributeIds.Length; i++)
        {
            int attributeId = superseded.AttributeIds[i];
            if (Array.IndexOf(latest.AttributeIds, attributeId) >= 0)
                continue;
            if (attributeId == InterludeStatus.CurHp && !latestHasHp && IsStaleHp(supersededHp, authoritativeBeforeLatest))
                continue;
            ids.Add(attributeId);
            values.Add(superseded.Values[i]);
        }

        ids.AddRange(latest.AttributeIds);
        values.AddRange(latest.Values);

        bool injectedHp = false;
        bool injectedHpIsSkillCost = false;
        if (!latestHasHp && !ids.Contains(InterludeStatus.CurHp) && supersededHasHp && authoritativeBeforeLatest is { } auth)
        {
            ids.Add(InterludeStatus.CurHp);
            values.Add(auth.CurHp);
            injectedHp = true;
            injectedHpIsSkillCost = auth.HpIsSkillCost;
        }

        bool mergedIncludesHp = latestHasHp || ids.Contains(InterludeStatus.CurHp);
        bool hpIsSkillCost = mergedIncludesHp &&
                             ResolveHpIsSkillCost(supersededHasHp, latestHasHp, superseded.HpIsSkillCost, latest.HpIsSkillCost, injectedHp, injectedHpIsSkillCost);
        merged = new StatusUpdateMsg
        {
            ObjectId = latest.ObjectId,
            AttributeIds = [.. ids],
            Values = [.. values],
            HpIsSkillCost = hpIsSkillCost
        };
        return true;
    }

    static bool IsStaleHp(int supersededHp, AuthoritativeHp? authoritativeBeforeLatest) =>
        authoritativeBeforeLatest is { } auth && auth.CurHp != supersededHp;

    static bool ResolveHpIsSkillCost(
        bool supersededHasHp,
        bool latestHasHp,
        bool supersededFlag,
        bool latestFlag,
        bool injectedHp,
        bool injectedFlag)
    {
        if (supersededHasHp && latestHasHp)
            return supersededFlag && latestFlag;
        if (latestHasHp)
            return latestFlag;
        if (injectedHp)
            return injectedFlag;
        return supersededFlag;
    }
}