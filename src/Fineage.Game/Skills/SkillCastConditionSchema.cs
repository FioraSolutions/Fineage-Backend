using System.Text.Json;

namespace Fineage.Game.Skills;

/// <summary>
/// Load-time validation for <see cref="SkillCastCondition"/> trees in <c>skills.json</c>.
/// Unknown ops/attributes fail catalog load (not only at cast time).
/// </summary>
public static class SkillCastConditionSchema
{
    static readonly HashSet<string> PlayerAttrs = new(StringComparer.OrdinalIgnoreCase)
    {
        "invsize", "weight", "hp", "mp", "charges", "chargesbylevel", "level", "levelrange", "sex", "races",
        "elementseeds", "elementseed", "elementseedcount", "elementseedrequire",
        "spellforce", "battleforce", "olympiad", "riding",
        "activeeffectid", "activeeffectlevel",
        "activeskillid", "activeskilllevel", "insidezoneid", "insidezoneids", "cansweep", "cansummon",
        "cansummonsiegegolem", "cancreatebase", "cantakecastle", "canescape", "canresurrect", "callpc",
        "siegezone", "isridingstrider", "flying", "resting", "moving", "running", "standing", "behind",
        "front", "chaotic", "clanhall",
    };

    static readonly HashSet<string> TargetAttrs = new(StringComparer.OrdinalIgnoreCase)
    {
        "race", "raceids", "npcids", "npctype", "mypartyexceptme", "activeskillid", "hpminmax",
    };

    static readonly HashSet<string> GameAttrs = new(StringComparer.OrdinalIgnoreCase)
    {
        "time", "chance",
    };

    public static IReadOnlyList<string> CollectValidationErrors(IEnumerable<SkillDefinition> skills)
    {
        var errors = new List<string>();
        foreach (var skill in skills)
        {
            foreach (var block in skill.CastConditionBlocks)
                Walk(block.Condition, $"skills.json skill {skill.SkillId} castCondition", errors);
        }

        return errors;
    }

    static void Walk(SkillCastCondition node, string path, List<string> errors)
    {
        switch (node.Op)
        {
            case "and" or "or":
                if (node.Items is null or { Count: 0 })
                {
                    errors.Add($"{path}: {node.Op} requires items");
                    return;
                }

                foreach (var child in node.Items)
                    Walk(child, path, errors);
                return;
            case "not":
                if (node.Item is null)
                {
                    errors.Add($"{path}: not requires item");
                    return;
                }

                Walk(node.Item, path, errors);
                return;
            case "using":
                bool kinds = node.Kinds is { Length: > 0 };
                bool slots = node.Slots is { Length: > 0 };
                if (!kinds && !slots)
                    errors.Add($"{path}: using requires kinds or slots");
                return;
            case "player":
                if (node.Player is null or { Count: 0 })
                {
                    errors.Add($"{path}: player node has no attributes");
                    return;
                }

                foreach (var key in node.Player.Keys)
                {
                    if (key.Equals("op", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!PlayerAttrs.Contains(key))
                        errors.Add($"{path}: unsupported player.{key}");
                }

                return;
            case "target":
                if (node.Target is null or { Count: 0 })
                {
                    errors.Add($"{path}: target node has no attributes");
                    return;
                }

                foreach (var key in node.Target.Keys)
                {
                    if (key.Equals("op", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!TargetAttrs.Contains(key))
                        errors.Add($"{path}: unsupported target.{key}");
                }

                return;
            case "game":
                if (node.Game is null or { Count: 0 })
                {
                    errors.Add($"{path}: game node has no attributes");
                    return;
                }

                foreach (var key in node.Game.Keys)
                {
                    if (key.Equals("op", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!GameAttrs.Contains(key))
                        errors.Add($"{path}: unsupported game.{key}");
                }

                return;
            default:
                errors.Add($"{path}: unknown op '{node.Op}'");
                return;
        }
    }

    /// <summary>Validate raw JSON shape before <see cref="SkillCastCondition.Parse"/> (generator/CI).</summary>
    public static void ValidateJsonElement(JsonElement root, string path)
    {
        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException($"{path}: castCondition must be an object");
        if (!root.TryGetProperty("op", out _))
            throw new InvalidDataException($"{path}: castCondition missing op");

        var cond = SkillCastCondition.Parse(root);
        if (cond is null)
            throw new InvalidDataException($"{path}: castCondition could not be parsed");
        var errors = new List<string>();
        Walk(cond, path, errors);
        if (errors.Count > 0)
            throw new InvalidDataException(string.Join("; ", errors));
    }
}