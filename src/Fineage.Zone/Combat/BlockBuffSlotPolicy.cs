using Fineage.Game.Skills;

namespace Fineage.Zone.Combat;

/// <summary>
/// Mobius <c>BlockBuffSlot</c> + aCis stack metadata: blocked abnormal slots reject incoming buffs
/// before <see cref="ZoneAbnormals.Apply"/> (no suspend, no eviction, no bar write).
/// </summary>
public static class BlockBuffSlotPolicy
{
    public static bool IsBuffBlocked(
        IEnumerable<ZoneAbnormalEntry> liveAbnormals,
        int incomingSkillId,
        int incomingSkillLevel,
        string incomingMobiusSlot,
        bool incomingIsDebuff,
        SkillEffectCatalog effectCatalog,
        AcisSkillEffectStackCatalog stackCatalog,
        EffectListSlotPolicy.SkillResolver skillResolver)
    {
        if (incomingIsDebuff || incomingSkillId <= 0)
            return false;

        string incomingStackType = ResolveIncomingStackType(
            stackCatalog, incomingSkillId, incomingSkillLevel);

        foreach (var blocked in CollectBlockedTokens(liveAbnormals, effectCatalog, skillResolver))
        {
            if (TokenBlocksIncoming(blocked, incomingMobiusSlot, incomingStackType))
                return true;
        }

        return false;
    }

    internal static IEnumerable<string> CollectBlockedTokens(
        IEnumerable<ZoneAbnormalEntry> liveAbnormals,
        SkillEffectCatalog effectCatalog,
        EffectListSlotPolicy.SkillResolver skillResolver)
    {
        foreach (var ab in liveAbnormals)
        {
            if (!BlockerAbnormalIsActive(ab, skillResolver))
                continue;
            if (!effectCatalog.TryGet(ab.Id, out var rows))
                continue;
            foreach (var row in rows)
            {
                if (!row.Name.Equals(PlayableAttackRules.BlockBuffSlotEffect, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (string.IsNullOrWhiteSpace(row.Slot))
                    continue;
                foreach (var part in row.Slot.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    yield return part;
            }
        }
    }

    internal static bool TokenBlocksIncoming(string blockedToken, string incomingMobiusSlot, string incomingStackType)
    {
        if (string.IsNullOrWhiteSpace(blockedToken))
            return false;
        string blocked = NormalizeSlotKey(blockedToken);
        if (blocked.Length == 0)
            return false;

        foreach (var incoming in IncomingKeys(incomingMobiusSlot, incomingStackType))
        {
            if (incoming.Length == 0)
                continue;
            if (string.Equals(blocked, incoming, StringComparison.Ordinal))
                return true;
            if (blocked.StartsWith("IMPROVE_", StringComparison.Ordinal) &&
                string.Equals(blocked[8..], incoming, StringComparison.Ordinal))
                return true;
            if (incoming.StartsWith("IMPROVE_", StringComparison.Ordinal) &&
                string.Equals(incoming[8..], blocked, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    static IEnumerable<string> IncomingKeys(string mobiusSlot, string stackType)
    {
        if (!string.IsNullOrWhiteSpace(mobiusSlot))
            yield return NormalizeSlotKey(mobiusSlot);
        if (!string.IsNullOrWhiteSpace(stackType) &&
            !string.Equals(stackType, "none", StringComparison.OrdinalIgnoreCase))
            yield return NormalizeSlotKey(stackType);
    }

    static string ResolveIncomingStackType(
        AcisSkillEffectStackCatalog stackCatalog,
        int skillId,
        int skillLevel)
    {
        if (stackCatalog.TryGet(skillId, skillLevel, out var row) && row.StackType.Length > 0)
            return row.StackType;
        return "none";
    }

    public static bool BlockerAbnormalIsActive(ZoneAbnormalEntry ab, EffectListSlotPolicy.SkillResolver resolve)
    {
        if (resolve.IsDebuff(ab.Id))
            return true;
        if (string.IsNullOrWhiteSpace(ab.StackType) ||
            string.Equals(ab.StackType, "none", StringComparison.OrdinalIgnoreCase))
            return true;
        return ab.StackInUse;
    }

    /// <summary>Mobius <c>AbnormalType</c> and aCis <c>stackType</c> share one case-insensitive key space.</summary>
    public static string NormalizeSlotKey(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "";
        return value.Trim().Replace('-', '_').ToUpperInvariant();
    }
}