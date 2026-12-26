namespace Fineage.Protocol;

/// <summary>
/// Shared rules for coalescing <see cref="StatusUpdateMsg"/> frames (world fan-out batch and per-connection outbound mailbox).
/// HP must not roll back when a newer CurHp was already emitted for the same subject; <see cref="StatusUpdateMsg.HpIsSkillCost"/>
/// must not be OR-combined — incompatible HP semantics keep separate frames. Cur/Max vitals pairs are never mixed across
/// partial updates: a newer frame that sends only the current or only the max value does not resurrect the paired attribute
/// from an older frame.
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
    /// <see cref="StatusUpdateMsg.HpIsSkillCost"/> (hit reaction vs skill cost must stay distinct), or when
    /// an MP-only <paramref name="latest"/> would merge into a superseded per-audience CurHp that is stale
    /// versus <paramref name="authoritativeBeforeLatest"/> (no cross-audience HP injection).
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

        if (supersededHasHp && !latestHasHp && IsStaleHp(supersededHp, authoritativeBeforeLatest))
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
            ids.Add(attributeId);
            values.Add(superseded.Values[i]);
        }

        ids.AddRange(latest.AttributeIds);
        values.AddRange(latest.Values);
        StripOrphanVitalMaxesFromOlderPartial(latest, ids, values);

        bool mergedIncludesHp = latestHasHp || ids.Contains(InterludeStatus.CurHp);
        bool hpIsSkillCost = mergedIncludesHp &&
                             ResolveHpIsSkillCost(supersededHasHp, latestHasHp, superseded.HpIsSkillCost, latest.HpIsSkillCost);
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

    static bool ResolveHpIsSkillCost(bool supersededHasHp, bool latestHasHp, bool supersededFlag, bool latestFlag)
    {
        if (supersededHasHp && latestHasHp)
            return supersededFlag && latestFlag;
        if (latestHasHp)
            return latestFlag;
        return supersededFlag;
    }

    /// <summary>
    /// Cur/Max vitals travel together. A newer partial that carries only the current or only the max value
    /// must not resurrect the paired attribute from an older frame.
    /// </summary>
    static void StripOrphanVitalMaxesFromOlderPartial(StatusUpdateMsg latest, List<int> ids, List<int> values)
    {
        StripOrphanVitalPair(latest, ids, values, InterludeStatus.CurHp, InterludeStatus.MaxHp);
        StripOrphanVitalPair(latest, ids, values, InterludeStatus.CurMp, InterludeStatus.MaxMp);
        StripOrphanVitalPair(latest, ids, values, InterludeStatus.CurCp, InterludeStatus.MaxCp);
    }

    static void StripOrphanVitalPair(StatusUpdateMsg latest, List<int> ids, List<int> values, int curId, int maxId)
    {
        bool latestHasCur = ContainsAttribute(latest, curId);
        bool latestHasMax = ContainsAttribute(latest, maxId);
        if (latestHasCur && !latestHasMax)
            RemoveAttribute(ids, values, maxId);
        else if (latestHasMax && !latestHasCur)
            RemoveAttribute(ids, values, curId);
    }

    static bool ContainsAttribute(StatusUpdateMsg status, int attributeId) =>
        Array.IndexOf(status.AttributeIds, attributeId) >= 0;

    static void RemoveAttribute(List<int> ids, List<int> values, int attributeId)
    {
        int index = ids.IndexOf(attributeId);
        if (index < 0)
            return;
        ids.RemoveAt(index);
        values.RemoveAt(index);
    }
}