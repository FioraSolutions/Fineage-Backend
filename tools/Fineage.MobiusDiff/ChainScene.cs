using System.Text.Json;
using System.Text.Json.Serialization;

namespace Fineage.MobiusDiff;

/// <summary>
/// One executable progression/economy chain (#982). A chain is a list of ticks; each tick runs one production action
/// against a live <c>ZoneWorld</c> and asserts what the player and the world ended up with. Unlike the AI scenes this
/// is not a differential trace: the expected values are a committed golden written from the Mobius CT0 rule the chain
/// exercises, and every refusal step names the exact code, line and log record it must produce.
/// </summary>
public sealed class ChainScene
{
    public string Id { get; set; } = "";
    public string Description { get; set; } = "";

    /// <summary><c>progression</c> or <c>economy</c>; the manifest counts both.</summary>
    public string Category { get; set; } = "";

    /// <summary>Mobius CT0 source paths this chain is built from.</summary>
    public List<string> Mobius { get; set; } = [];

    /// <summary>Seed for the world's random streams so the chain replays identically.</summary>
    public int Seed { get; set; }

    /// <summary>Wall clock the scene starts at, so period actors (olympiad, seven signs, siege) see a known time.</summary>
    public string StartAt { get; set; } = "";

    public List<ChainActor> Actors { get; set; } = [];
    public List<ChainStep> Steps { get; set; } = [];

    public ChainOracle Oracle { get; set; } = new();
}

public sealed class ChainActor
{
    /// <summary>Scene role used by steps and observations.</summary>
    public string Key { get; set; } = "player";
    public int ClassId { get; set; } = 0;
    public int Level { get; set; } = 1;
    public int Race { get; set; }
    public int Sp { get; set; }

    /// <summary>Noblesse on entry, so a chain can reach a noble-only action without the full quest chain.</summary>
    public bool Noble { get; set; }

    /// <summary>Skills the character already knows on entry, as <c>skillId:level</c> (e.g. <c>248:1</c> Crystallize).</summary>
    public Dictionary<string, int> LearnedSkills { get; set; } = [];

    /// <summary>Recipes already in the book on entry, so a craft chain skips the scroll step when it is not the subject.</summary>
    public List<int> KnownRecipes { get; set; } = [];

    /// <summary>Started quests on entry as <c>questId:cond</c>, so a chain reaches a gate already met.</summary>
    public Dictionary<string, int> Quests { get; set; } = [];

    /// <summary>An inactive subclass slot on entry (index 1), so a chain reaches a subclass-gated rule.</summary>
    public ChainSubclass? Subclass { get; set; }

    /// <summary>Whole bag: <c>itemId</c>, <c>count</c>, <c>enchant</c>.</summary>
    public List<ChainItem> Items { get; set; } = [];
}

public sealed class ChainItem
{
    public int ItemId { get; set; }
    public long Count { get; set; } = 1;
    public int Enchant { get; set; }
}

/// <summary>An inactive subclass slot the character carries on entry (Mobius <c>character_subclasses</c> row).</summary>
public sealed class ChainSubclass
{
    public int Index { get; set; } = 1;
    public int ClassId { get; set; }
    public int Level { get; set; } = 75;

    /// <summary>SP stored in the slot: Mobius keeps SP per class index, so a switch takes the slot's SP.</summary>
    public int Sp { get; set; }
}

/// <summary>
/// One production action plus what it must leave behind. <see cref="Action"/> is the production entry name —
/// <c>bypass</c>, <c>learn-skill</c>, <c>crystallize</c>, <c>recipe-make</c>, <c>manor</c>, <c>olympiad</c>,
/// <c>siege</c>, <c>seven-signs</c>, <c>lottery</c>, <c>raid-points</c> — and the runner translates it to the real call.
/// </summary>
public sealed class ChainStep
{
    public string Key { get; set; } = "";
    public string Actor { get; set; } = "player";
    public string Action { get; set; } = "";
    public Dictionary<string, string> Args { get; set; } = [];

    /// <summary>The rejection code the production path must return, or null for a success step.</summary>
    public string? ExpectCode { get; set; }

    /// <summary>The SystemMessage id the player must see on this step (0 = no line expected).</summary>
    public int ExpectLine { get; set; }

    /// <summary>The refusal code the journal must record (only for <see cref="ExpectCode"/> steps).</summary>
    public string? ExpectRefusal { get; set; }

    /// <summary>World state to assert after the step, as <c>name = value</c> pairs.</summary>
    public Dictionary<string, string> Expect { get; set; } = [];
}

public sealed class ChainOracle
{
    /// <summary>Committed golden path.</summary>
    public string Golden { get; set; } = "";

    /// <summary>How the expected numbers were derived; must not be Fineage output.</summary>
    public string Kind { get; set; } = "mobius-rule-golden";

    public bool FineageOutputUsed { get; set; }
    public bool FullServerVerified { get; set; }
    public string Blocker { get; set; } = "";
    public List<string> Sources { get; set; } = [];
}

public static class ChainSceneJson
{
    internal static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static ChainScene Load(string path)
    {
        using var stream = File.OpenRead(path);
        return JsonSerializer.Deserialize<ChainScene>(stream, Options)
               ?? throw new InvalidDataException($"{path}: empty chain scene");
    }

    public static void Write(ChainScene scene, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var stream = File.Create(path);
        JsonSerializer.Serialize(stream, scene, new JsonSerializerOptions(Options) { WriteIndented = true });
        stream.WriteByte((byte)'\n');
    }
}
