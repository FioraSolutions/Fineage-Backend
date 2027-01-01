using System.Text.Json;

namespace Fineage.Game.Services;

/// <summary>aCis Interlude C6 <c>custom.MissQueen</c>: one-time weapon exchange coupons and reward bitmask bits.</summary>
public sealed class NewbieCouponCatalog
{
    public const string FileName = "newbie-coupons.json";

    public const string ScriptId = "MissQueen";

    /// <summary>aCis <c>NEWBIE_REWARD</c> bit on <c>Player.getNewbie()</c>.</summary>
    public const int ApprenticeCouponBit = 16;

    /// <summary>aCis <c>TRAVELER_REWARD</c> bit.</summary>
    public const int TravelerCouponBit = 32;

    static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    NewbieCouponCatalog(
        bool enabled,
        int apprenticeCouponItemId,
        int travelerCouponItemId,
        int minLevel,
        int maxLevel,
        int apprenticeMultisellId,
        int travelerMultisellId,
        IReadOnlyList<int> npcIds)
    {
        Enabled = enabled;
        ApprenticeCouponItemId = apprenticeCouponItemId;
        TravelerCouponItemId = travelerCouponItemId;
        MinLevel = minLevel;
        MaxLevel = maxLevel;
        ApprenticeMultisellId = apprenticeMultisellId;
        TravelerMultisellId = travelerMultisellId;
        NpcIds = npcIds;
    }

    public bool Enabled { get; }

    public int ApprenticeCouponItemId { get; }

    public int TravelerCouponItemId { get; }

    public int MinLevel { get; }

    public int MaxLevel { get; }

    public int ApprenticeMultisellId { get; }

    public int TravelerMultisellId { get; }

    public IReadOnlyList<int> NpcIds { get; }

    public static NewbieCouponCatalog Parse(string json, string source)
    {
        var file = JsonSerializer.Deserialize<NewbieCouponFileDto>(json, JsonOptions)
                   ?? throw new InvalidDataException($"{source} was empty.");
        if (file.ApprenticeCouponItemId <= 0)
            throw new InvalidDataException($"{source} apprenticeCouponItemId must be positive.");
        if (file.TravelerCouponItemId <= 0)
            throw new InvalidDataException($"{source} travelerCouponItemId must be positive.");
        if (file.MinLevel < 1 || file.MaxLevel < file.MinLevel)
            throw new InvalidDataException($"{source} has invalid minLevel/maxLevel.");
        if (file.ApprenticeMultisellId <= 0 || file.TravelerMultisellId <= 0)
            throw new InvalidDataException($"{source} multisell ids must be positive.");
        if (file.NpcIds == null || file.NpcIds.Count == 0)
            throw new InvalidDataException($"{source} needs npcIds.");
        var npcs = new List<int>();
        foreach (int npcId in file.NpcIds)
        {
            if (npcId <= 0)
                throw new InvalidDataException($"{source} lists non-positive npcId {npcId}.");
            if (!npcs.Contains(npcId))
                npcs.Add(npcId);
        }

        return new NewbieCouponCatalog(
            file.Enabled,
            file.ApprenticeCouponItemId,
            file.TravelerCouponItemId,
            file.MinLevel,
            file.MaxLevel,
            file.ApprenticeMultisellId,
            file.TravelerMultisellId,
            npcs);
    }

    public static NewbieCouponCatalog LoadDefault()
    {
        var path = TeleportCatalog.FindFile(FileName) ?? throw new FileNotFoundException($"Could not find data/{FileName}.");
        return Parse(File.ReadAllText(path), path);
    }

    sealed class NewbieCouponFileDto
    {
        public bool Enabled { get; set; } = true;
        public int ApprenticeCouponItemId { get; set; }
        public int TravelerCouponItemId { get; set; }
        public int MinLevel { get; set; } = 6;
        public int MaxLevel { get; set; } = 25;
        public int ApprenticeMultisellId { get; set; }
        public int TravelerMultisellId { get; set; }
        public List<int>? NpcIds { get; set; }
    }
}