using System.Text.Json;

namespace Fineage.Game.Skills;

/// <summary>
/// Every <c>&lt;player insideZoneId="N"/&gt;</c> in a cast-condition tree, in traversal order. One walker shared by the
/// boot validation and anything else that must know which zones a skill names, so the set can never be read two
/// different ways: the evaluator answers the key by lowercasing it (<c>SkillCastConditionEvaluator.cs</c>), the parser
/// keeps attributes in a case-insensitive dictionary (<see cref="SkillCastCondition"/>), and this walk reads it the same
/// way.
/// </summary>
public static class SkillCastConditionZones
{
    /// <summary>
    /// Yields each named zone id. <paramref name="Id"/> is null when the attribute value is not an integer: the
    /// evaluator fails such a condition closed at cast time, so a loader that validates the data must still see the
    /// raw value instead of dropping the row silently.
    /// </summary>
    public static IEnumerable<(int? Id, string Raw)> InsideZoneIds(SkillCastCondition? root)
    {
        if (root == null)
            yield break;

        if (string.Equals(root.Op, "player", StringComparison.OrdinalIgnoreCase) && root.Player != null)
        {
            if (root.Player.TryGetValue("insideZoneId", out var el))
            {
                if (el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out int id))
                    yield return (id, el.GetRawText());
                else if (el.ValueKind == JsonValueKind.String && int.TryParse(el.GetString(), out id))
                    yield return (id, el.GetString() ?? "");
                else
                    yield return (null, el.ValueKind == JsonValueKind.String ? el.GetString() ?? "" : el.GetRawText());
            }

            if (root.Player.TryGetValue("insideZoneIds", out var list))
            {
                if (list.ValueKind != JsonValueKind.Array || list.GetArrayLength() == 0)
                {
                    yield return (null, list.GetRawText());
                }
                else
                {
                    foreach (var idEl in list.EnumerateArray())
                    {
                        if (idEl.ValueKind == JsonValueKind.Number && idEl.TryGetInt32(out int id))
                            yield return (id, idEl.GetRawText());
                        else if (idEl.ValueKind == JsonValueKind.String && int.TryParse(idEl.GetString(), out id))
                            yield return (id, idEl.GetString() ?? "");
                        else
                            yield return (null, idEl.GetRawText());
                    }
                }
            }
        }

        if (root.Items != null)
        {
            foreach (var child in root.Items)
            {
                foreach (var zone in InsideZoneIds(child))
                    yield return zone;
            }
        }

        if (root.Item != null)
        {
            foreach (var zone in InsideZoneIds(root.Item))
                yield return zone;
        }
    }
}
