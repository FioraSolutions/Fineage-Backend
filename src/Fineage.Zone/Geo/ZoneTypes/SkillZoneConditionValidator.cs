using Fineage.Game.RequiredData;
using Fineage.Game.Skills;

namespace Fineage.Zone.Geo.ZoneTypes;

/// <summary>
/// Boot gate for <c>&lt;player insideZoneId="N"/&gt;</c> skill conditions. Mobius registers every zone at startup and
/// <c>ConditionPlayerInsideZoneId</c> only ever tests <c>ZoneManager.getZones(effector)</c> membership
/// (<c>ConditionPlayerInsideZoneId.java:41-53</c>, <c>ZoneManager.java:643-655</c>): an id no zone row carries is not
/// "outside", it is a datapack hole that makes the condition unsatisfiable for the whole life of the process. Fineage
/// therefore refuses such a skill catalog when the world binds it instead of answering <c>false</c> at the first cast —
/// a missing id costs one boot, not a silently dead skill.
/// </summary>
public static class SkillZoneConditionValidator
{
    /// <summary>
    /// Throws <see cref="RequiredDataException"/> when any skill condition names a zone id
    /// <paramref name="zones"/> does not have. The message carries the skill id, the zone id and the skill catalog path,
    /// so the data hole can be fixed without reading the loader.
    /// </summary>
    public static void RequireKnownZoneIds(SkillCatalog skills, ZoneTypeRegistry zones)
    {
        ArgumentNullException.ThrowIfNull(skills);
        ArgumentNullException.ThrowIfNull(zones);

        List<(int SkillId, string Detail)> holes = [];
        foreach (var (skillId, id, raw) in skills.InsideZoneIds)
        {
            if (id is int zoneId && zoneId > 0 && zones.HasId(zoneId))
                continue;
            holes.Add((skillId, id is int missing
                ? $"insideZoneId={missing}"
                : $"insideZoneId=\"{raw}\" is not a zone id"));
        }

        if (holes.Count == 0)
            return;

        var first = holes[0];
        throw new RequiredDataException(
            RequiredDataKind.Skill,
            first.SkillId.ToString(),
            skills.Source,
            $"{holes.Count} skill cast condition(s) name a zone id data/{ZoneTypeRegistry.FileName} does not define, " +
            "so the condition could never hold:\n  " +
            string.Join("\n  ", holes.Select(h => $"skill {h.SkillId} {h.Detail}")));
    }
}
