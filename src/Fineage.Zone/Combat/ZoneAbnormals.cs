using Fineage.Game.Skills;
using Fineage.Protocol;

namespace Fineage.Zone.Combat;

public readonly struct ZoneAbnormalApplyArgs
{
    public int EffectId { get; init; }
    public int AbnormalLevel { get; init; }
    public int DurationSeconds { get; init; }
    public long NowUnixMs { get; init; }
    public int SkillLevel { get; init; }
    public string MobiusSlot { get; init; }
    public int EffectorObjectId { get; init; }
    public string StackType { get; init; }
    public float StackOrder { get; init; }
    public bool IsDebuff { get; init; }
    public string AcisSkillType { get; init; }
    public bool IsHerb { get; init; }
    public bool IsSevenSigns { get; init; }
    public int MaxBuffCount { get; init; }
    public EffectListSlotPolicy.SkillResolver SkillResolver { get; init; }

    public static ZoneAbnormalApplyArgs FromCatalog(
        AcisSkillEffectStackCatalog catalog,
        int effectId,
        int skillLevel,
        int abnormalLevel,
        int durationSeconds,
        long nowUnixMs,
        string mobiusSlot,
        int effectorObjectId,
        SkillDefinition? template,
        EffectListSlotPolicy.SkillResolver skillResolver,
        int maxBuffCount,
        bool isHerb,
        bool isSevenSigns)
    {
        string stackType = "none";
        float stackOrder = 0;
        bool isDebuff = template?.IsDebuff ?? false;
        string acisSkillType = template?.AcisSkillType ?? "";
        if (catalog.TryGet(effectId, skillLevel, out var row))
        {
            stackType = row.StackType;
            stackOrder = row.StackOrder;
            isDebuff = row.IsDebuff;
            if (row.AcisSkillType.Length > 0)
                acisSkillType = row.AcisSkillType;
        }

        return new ZoneAbnormalApplyArgs
        {
            EffectId = effectId,
            AbnormalLevel = abnormalLevel,
            DurationSeconds = durationSeconds,
            NowUnixMs = nowUnixMs,
            SkillLevel = skillLevel,
            MobiusSlot = mobiusSlot ?? "",
            EffectorObjectId = effectorObjectId,
            StackType = stackType,
            StackOrder = stackOrder,
            IsDebuff = isDebuff,
            AcisSkillType = acisSkillType,
            IsHerb = isHerb,
            IsSevenSigns = isSevenSigns,
            MaxBuffCount = maxBuffCount,
            SkillResolver = skillResolver
        };
    }
}

public static partial class ZoneAbnormals
{
    public static int RemainingSeconds(long nowUnixMs, ZoneAbnormalEntry entry)
    {
        if (entry.ExpiresAtUnixMs <= nowUnixMs)
            return 0;
        long remainingMs = entry.ExpiresAtUnixMs - nowUnixMs;
        return (int)Math.Max(1, (remainingMs + 999) / 1000);
    }

    public static AbnormalEffectMsg ToWire(long nowUnixMs, ZoneAbnormalEntry entry, string visual = "") => new()
    {
        Id = entry.Id,
        Value = entry.Value > 0 ? entry.Value : Math.Max(1, entry.SkillLevel),
        DurationSeconds = RemainingSeconds(nowUnixMs, entry),
        Slot = entry.Slot ?? "",
        Visual = visual ?? ""
    };

    /// <summary>
    /// aCis <c>CharEffectList.addEffectFromQueue</c> + stack groups. Returns false when the effect is not applied.
    /// </summary>
    public static bool Apply(IList<ZoneAbnormalEntry> list, in ZoneAbnormalApplyArgs args)
    {
        if (args.EffectId <= 0 || args.DurationSeconds <= 0)
            return false;

        // Mobius EffectList.add: a named abnormalType is exclusive when it is not already governed
        // by the same aCis stackType group (Might + Pa'agrian Gift share PA_UP and pa_up — stack wins).
        if (!string.IsNullOrWhiteSpace(args.MobiusSlot))
        {
            int bySlot = FindIndexBySlot(list, args.MobiusSlot);
            if (bySlot >= 0)
            {
                var occupant = list[bySlot];
                if (occupant.Id == args.EffectId)
                {
                    RemoveAt(list, bySlot);
                }
                else
                {
                    string incomingStack = NormalizeStackType(args.StackType);
                    bool sameAcisStack = !IsNoneStack(incomingStack) &&
                        string.Equals(incomingStack, occupant.StackType, StringComparison.OrdinalIgnoreCase);
                    if (!sameAcisStack)
                    {
                        if (args.AbnormalLevel < occupant.Value)
                            return false;
                        RemoveAt(list, bySlot);
                    }
                }
            }
        }

        if (args.IsDebuff && RejectsDuplicateDebuff(list, args))
            return false;

        if (!args.IsDebuff)
        {
            RemoveSameSkillBuff(list, args);
            if (EffectListSlotPolicy.TryPrepareBuffSlot(
                    list,
                    args.StackType,
                    args.AcisSkillType,
                    args.IsHerb,
                    args.IsSevenSigns,
                    args.MaxBuffCount,
                    args.SkillResolver))
                return false;
        }
        else
        {
            RemoveSameSkillBuff(list, args);
        }

        long expires = args.NowUnixMs + args.DurationSeconds * 1000L;
        var entry = new ZoneAbnormalEntry
        {
            Id = args.EffectId,
            Value = args.AbnormalLevel,
            SkillLevel = args.SkillLevel,
            Slot = args.MobiusSlot ?? "",
            StackType = NormalizeStackType(args.StackType),
            StackOrder = args.StackOrder,
            StackInUse = true,
            ExpiresAtUnixMs = expires,
            EffectorObjectId = args.EffectorObjectId
        };

        if (IsNoneStack(entry.StackType))
        {
            list.Add(entry);
            return true;
        }

        InsertStacked(list, entry);
        return true;
    }

    /// <summary>Test / legacy entry point without buff-cap policy (max buffs unlimited).</summary>
    public static bool Apply(
        IList<ZoneAbnormalEntry> list,
        int effectId,
        int value,
        int durationSeconds,
        long nowUnixMs,
        int skillLevel = 0,
        string slot = "",
        int effectorObjectId = 0,
        string stackType = "none",
        float stackOrder = 0,
        bool isDebuff = false) =>
        Apply(list, new ZoneAbnormalApplyArgs
        {
            EffectId = effectId,
            AbnormalLevel = value,
            DurationSeconds = durationSeconds,
            NowUnixMs = nowUnixMs,
            SkillLevel = skillLevel,
            MobiusSlot = slot,
            EffectorObjectId = effectorObjectId,
            StackType = stackType,
            StackOrder = stackOrder,
            IsDebuff = isDebuff,
            MaxBuffCount = int.MaxValue,
            SkillResolver = default
        });

    public static bool TickExpired(IList<ZoneAbnormalEntry> list, long nowUnixMs)
    {
        bool changed = false;
        for (int i = list.Count - 1; i >= 0; i--)
        {
            if (list[i].ExpiresAtUnixMs <= nowUnixMs)
            {
                bool wasLeader = list[i].StackInUse;
                string stackType = list[i].StackType;
                list.RemoveAt(i);
                if (wasLeader && !IsNoneStack(stackType))
                    PromoteStackLeader(list, stackType);
                changed = true;
            }
        }

        return changed;
    }

    public static int DispelByCategory(
        IList<ZoneAbnormalEntry> list,
        Func<ZoneAbnormalEntry, bool> isCategory,
        Func<ZoneAbnormalEntry, bool> roll,
        int max)
    {
        if (max <= 0 || list.Count == 0)
            return 0;
        int removed = 0;
        for (int i = list.Count - 1; i >= 0 && removed < max; i--)
        {
            var entry = list[i];
            if (!isCategory(entry) || !roll(entry))
                continue;
            RemoveAt(list, i);
            removed++;
        }
        return removed;
    }

    public static int DispelBySlot(IList<ZoneAbnormalEntry> list, string slot, int count)
    {
        if (string.IsNullOrWhiteSpace(slot) || count <= 0)
            return 0;
        int removed = 0;
        for (int i = list.Count - 1; i >= 0 && removed < count; i--)
        {
            if (list[i].Slot is { Length: > 0 } entrySlot &&
                string.Equals(entrySlot, slot, StringComparison.OrdinalIgnoreCase))
            {
                RemoveAt(list, i);
                removed++;
            }
        }

        return removed;
    }

    public static bool RemoveBySkillId(IList<ZoneAbnormalEntry> list, int skillId)
    {
        int index = FindIndex(list, skillId);
        if (index < 0)
            return false;
        RemoveAt(list, index);
        return true;
    }

    static void RemoveAt(IList<ZoneAbnormalEntry> list, int index)
    {
        var entry = list[index];
        bool wasLeader = entry.StackInUse;
        string stackType = entry.StackType;
        list.RemoveAt(index);
        if (wasLeader && !IsNoneStack(stackType))
            PromoteStackLeader(list, stackType);
    }

    static bool RejectsDuplicateDebuff(IList<ZoneAbnormalEntry> list, in ZoneAbnormalApplyArgs args)
    {
        foreach (var e in list)
        {
            if (e.Id == args.EffectId &&
                string.Equals(e.StackType, NormalizeStackType(args.StackType), StringComparison.OrdinalIgnoreCase) &&
                e.StackOrder == args.StackOrder)
                return true;
        }

        return false;
    }

    static void RemoveSameSkillBuff(IList<ZoneAbnormalEntry> list, in ZoneAbnormalApplyArgs args)
    {
        for (int i = list.Count - 1; i >= 0; i--)
        {
            var e = list[i];
            if (e.Id != args.EffectId)
                continue;
            if (string.Equals(e.StackType, NormalizeStackType(args.StackType), StringComparison.OrdinalIgnoreCase) &&
                e.StackOrder == args.StackOrder)
                RemoveAt(list, i);
        }
    }

    static void InsertStacked(IList<ZoneAbnormalEntry> list, ZoneAbnormalEntry incoming)
    {
        float incomingOrder = incoming.StackOrder;
        int leaderIndex = -1;
        float bestOrder = float.MinValue;
        for (int i = 0; i < list.Count; i++)
        {
            var e = list[i];
            if (!string.Equals(e.StackType, incoming.StackType, StringComparison.OrdinalIgnoreCase))
                continue;
            if (e.StackOrder > bestOrder)
            {
                bestOrder = e.StackOrder;
                leaderIndex = i;
            }
        }

        if (leaderIndex < 0)
        {
            incoming.StackInUse = true;
            list.Add(incoming);
            return;
        }

        if (incomingOrder > bestOrder)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i].StackType, incoming.StackType, StringComparison.OrdinalIgnoreCase))
                    list[i].StackInUse = false;
            }
            incoming.StackInUse = true;
            list.Add(incoming);
            return;
        }

        if (Math.Abs(incomingOrder - bestOrder) < 0.0001f)
        {
            for (int i = 0; i < list.Count; i++)
            {
                var e = list[i];
                if (!string.Equals(e.StackType, incoming.StackType, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (Math.Abs(e.StackOrder - bestOrder) < 0.0001f)
                    RemoveAt(list, i);
            }
            incoming.StackInUse = true;
            list.Add(incoming);
            return;
        }

        incoming.StackInUse = false;
        list.Add(incoming);
    }

    static void PromoteStackLeader(IList<ZoneAbnormalEntry> list, string stackType)
    {
        int leader = -1;
        float best = float.MinValue;
        for (int i = 0; i < list.Count; i++)
        {
            var e = list[i];
            if (!string.Equals(e.StackType, stackType, StringComparison.OrdinalIgnoreCase))
                continue;
            e.StackInUse = false;
            if (e.StackOrder > best)
            {
                best = e.StackOrder;
                leader = i;
            }
        }

        if (leader >= 0)
            list[leader].StackInUse = true;
    }

    static string NormalizeStackType(string? stackType)
    {
        if (string.IsNullOrWhiteSpace(stackType))
            return "none";
        return stackType.Trim();
    }

    static bool IsNoneStack(string stackType) =>
        stackType.Length == 0 || string.Equals(stackType, "none", StringComparison.OrdinalIgnoreCase);

    static int FindIndex(IList<ZoneAbnormalEntry> list, int effectId)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].Id == effectId)
                return i;
        }

        return -1;
    }

    static int FindIndexBySlot(IList<ZoneAbnormalEntry> list, string slot)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].Slot is { Length: > 0 } entrySlot &&
                string.Equals(entrySlot, slot, StringComparison.OrdinalIgnoreCase))
                return i;
        }

        return -1;
    }
}