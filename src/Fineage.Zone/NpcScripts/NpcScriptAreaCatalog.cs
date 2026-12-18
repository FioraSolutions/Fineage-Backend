using System.Text.Json;
using Fineage.Game.Services;

namespace Fineage.Zone.NpcScripts;

/// <summary>Mobius bypass tables for #919 area / grand-boss entry scripts.</summary>
public sealed class NpcScriptAreaCatalog
{
    public const string FileName = "npc-script-area-actors.json";

    static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public ToIVortexRules ToIVortex { get; }
    public EchoCrystalsRules EchoCrystals { get; }
    public ValakasTeleporterRules ValakasTeleporters { get; }
    public PaganTeleporterRules PaganTeleporters { get; }
    public BaiumEntryRules BaiumEntry { get; }
    public FrintezzaEntryRules FrintezzaEntry { get; }

    NpcScriptAreaCatalog(
        ToIVortexRules toIVortex,
        EchoCrystalsRules echoCrystals,
        ValakasTeleporterRules valakasTeleporters,
        PaganTeleporterRules paganTeleporters,
        BaiumEntryRules baiumEntry,
        FrintezzaEntryRules frintezzaEntry)
    {
        ToIVortex = toIVortex;
        EchoCrystals = echoCrystals;
        ValakasTeleporters = valakasTeleporters;
        PaganTeleporters = paganTeleporters;
        BaiumEntry = baiumEntry;
        FrintezzaEntry = frintezzaEntry;
    }

    public static NpcScriptAreaCatalog LoadDefault()
    {
        string? path = TeleportCatalog.FindFile(FileName);
        if (path == null)
            throw new FileNotFoundException($"Could not find data/{FileName}.");
        return Parse(File.ReadAllText(path), path);
    }

    public static NpcScriptAreaCatalog Parse(string json, string source = "inline")
    {
        var dto = JsonSerializer.Deserialize<RootDto>(json, JsonOptions)
            ?? throw new InvalidDataException($"{source}: empty {FileName}");
        if (dto.ToIVortex == null || dto.EchoCrystals == null || dto.ValakasTeleporters == null
            || dto.PaganTeleporters == null || dto.BaiumEntry == null || dto.FrintezzaEntry == null)
            throw new InvalidDataException($"{source}: missing section in {FileName}");
        return new NpcScriptAreaCatalog(
            ToIVortexRules.FromDto(dto.ToIVortex, source),
            EchoCrystalsRules.FromDto(dto.EchoCrystals, source),
            ValakasTeleporterRules.FromDto(dto.ValakasTeleporters, source),
            PaganTeleporterRules.FromDto(dto.PaganTeleporters, source),
            BaiumEntryRules.FromDto(dto.BaiumEntry, source),
            FrintezzaEntryRules.FromDto(dto.FrintezzaEntry, source));
    }

    internal sealed class RootDto
    {
        public ToIVortexDto? ToIVortex { get; set; }
        public EchoCrystalsDto? EchoCrystals { get; set; }
        public ValakasTeleporterDto? ValakasTeleporters { get; set; }
        public PaganTeleporterDto? PaganTeleporters { get; set; }
        public BaiumEntryDto? BaiumEntry { get; set; }
        public FrintezzaEntryDto? FrintezzaEntry { get; set; }
    }

    public sealed class ToIVortexRules
    {
        public required IReadOnlySet<int> NpcIds { get; init; }
        public required int TradeAdena { get; init; }
        public required IReadOnlyDictionary<string, int> Stones { get; init; }
        public required IReadOnlyDictionary<int, ToIFloor> Floors { get; init; }

        internal static ToIVortexRules FromDto(ToIVortexDto dto, string source) => Parse(dto, source);

        static ToIVortexRules Parse(ToIVortexDto dto, string source)
        {
            if (dto.NpcIds == null || dto.NpcIds.Count == 0)
                throw new InvalidDataException($"{source}: toIVortex.npcIds missing");
            if (dto.Floors == null || dto.Floors.Count == 0)
                throw new InvalidDataException($"{source}: toIVortex.floors missing");
            var floors = new Dictionary<int, ToIFloor>();
            foreach (var row in dto.Floors)
            {
                if (row.Floor <= 0)
                    throw new InvalidDataException($"{source}: toIVortex invalid floor {row.Floor}");
                if (!floors.TryAdd(row.Floor, new ToIFloor(row.X, row.Y, row.Z, row.StoneItemId)))
                    throw new InvalidDataException($"{source}: toIVortex duplicate floor {row.Floor}");
            }

            var stones = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (dto.Stones != null)
            {
                foreach (var pair in dto.Stones)
                    stones[pair.Key] = pair.Value;
            }

            return new ToIVortexRules
            {
                NpcIds = new HashSet<int>(dto.NpcIds),
                TradeAdena = dto.TradeAdena > 0 ? dto.TradeAdena : 100_000,
                Stones = stones,
                Floors = floors
            };
        }
    }

    public readonly record struct ToIFloor(int X, int Y, int Z, int StoneItemId);

    public sealed class EchoCrystalsRules
    {
        public required IReadOnlySet<int> NpcIds { get; init; }
        public required int CostAdena { get; init; }
        public required IReadOnlyDictionary<int, EchoScoreRecipe> Scores { get; init; }

        internal static EchoCrystalsRules FromDto(EchoCrystalsDto dto, string source) => Parse(dto, source);

        static EchoCrystalsRules Parse(EchoCrystalsDto dto, string source)
        {
            if (dto.NpcIds == null || dto.NpcIds.Count == 0)
                throw new InvalidDataException($"{source}: echoCrystals.npcIds missing");
            var scores = new Dictionary<int, EchoScoreRecipe>();
            if (dto.Scores != null)
            {
                foreach (var row in dto.Scores)
                {
                    if (row.ScoreItemId <= 0)
                        continue;
                    scores[row.ScoreItemId] = new EchoScoreRecipe(
                        row.CrystalItemId,
                        row.OkPage ?? "01",
                        row.NoAdenaPage ?? "02",
                        row.NoScorePage ?? "03");
                }
            }

            if (scores.Count == 0)
                throw new InvalidDataException($"{source}: echoCrystals.scores missing");

            return new EchoCrystalsRules
            {
                NpcIds = new HashSet<int>(dto.NpcIds),
                CostAdena = dto.CostAdena > 0 ? dto.CostAdena : 200,
                Scores = scores
            };
        }
    }

    public readonly record struct EchoScoreRecipe(int CrystalItemId, string OkPage, string NoAdenaPage, string NoScorePage);

    public sealed class ValakasTeleporterRules
    {
        public required IReadOnlySet<int> NpcIds { get; init; }
        public required int BossNpcId { get; init; }
        public required int FloatingStoneItemId { get; init; }
        public required int MaxLairPlayers { get; init; }
        public required Point3 HallOfFlames { get; init; }
        public required SpreadPoint LairTeleport { get; init; }
        public required SpreadPoint LairExit { get; init; }
        public required IReadOnlyDictionary<string, int> Doors { get; init; }

        internal static ValakasTeleporterRules FromDto(ValakasTeleporterDto dto, string source) => Parse(dto, source);

        static ValakasTeleporterRules Parse(ValakasTeleporterDto dto, string source)
        {
            if (dto.NpcIds == null || dto.NpcIds.Count == 0)
                throw new InvalidDataException($"{source}: valakasTeleporters.npcIds missing");
            var doors = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (dto.Doors != null)
            {
                foreach (var pair in dto.Doors)
                    doors[pair.Key] = pair.Value;
            }

            return new ValakasTeleporterRules
            {
                NpcIds = new HashSet<int>(dto.NpcIds),
                BossNpcId = dto.BossNpcId > 0 ? dto.BossNpcId : 29_028,
                FloatingStoneItemId = dto.FloatingStoneItemId > 0 ? dto.FloatingStoneItemId : 7267,
                MaxLairPlayers = dto.MaxLairPlayers > 0 ? dto.MaxLairPlayers : 200,
                HallOfFlames = ReadPoint(dto.HallOfFlames, source, "valakasTeleporters.hallOfFlames"),
                LairTeleport = ReadSpread(dto.LairTeleport, source, "valakasTeleporters.lairTeleport"),
                LairExit = ReadSpread(dto.LairExit, source, "valakasTeleporters.lairExit"),
                Doors = doors
            };
        }
    }

    public sealed class PaganTeleporterRules
    {
        public required IReadOnlySet<int> NpcIds { get; init; }
        public required IReadOnlySet<int> MirrorNpcIds { get; init; }
        public required int VisitorsMarkItemId { get; init; }
        public required int FadedVisitorsMarkItemId { get; init; }
        public required int PagansMarkItemId { get; init; }
        public required int DoorCloseMs { get; init; }
        public required int RoseGateDoorId { get; init; }
        public required IReadOnlyList<int> InnerGateDoorIds { get; init; }
        public required IReadOnlyDictionary<int, Point3> MirrorTeleports { get; init; }
        public required IReadOnlyDictionary<int, PaganTalkPages> TalkPages { get; init; }

        internal static PaganTeleporterRules FromDto(PaganTeleporterDto dto, string source) => Parse(dto, source);

        static PaganTeleporterRules Parse(PaganTeleporterDto dto, string source)
        {
            if (dto.NpcIds == null || dto.NpcIds.Count == 0)
                throw new InvalidDataException($"{source}: paganTeleporters.npcIds missing");
            var mirrors = new Dictionary<int, Point3>();
            if (dto.MirrorTeleports != null)
            {
                foreach (var pair in dto.MirrorTeleports)
                {
                    if (!int.TryParse(pair.Key, out int npcId))
                        throw new InvalidDataException($"{source}: pagan mirror key {pair.Key} is not an npc id");
                    mirrors[npcId] = ReadPoint(pair.Value, source, $"paganTeleporters.mirrorTeleports.{npcId}");
                }
            }

            var talk = new Dictionary<int, PaganTalkPages>();
            if (dto.TalkPages != null)
            {
                foreach (var pair in dto.TalkPages)
                {
                    if (!int.TryParse(pair.Key, out int npcId))
                        throw new InvalidDataException($"{source}: pagan talk key {pair.Key} is not an npc id");
                    talk[npcId] = new PaganTalkPages(pair.Value?.MissingItem, pair.Value?.Ok ?? "FadedMark.htm");
                }
            }

            var inner = dto.Doors?.InnerGates?.ToList() ?? [];
            if (inner.Count == 0)
                throw new InvalidDataException($"{source}: paganTeleporters.doors.innerGates missing");

            return new PaganTeleporterRules
            {
                NpcIds = new HashSet<int>(dto.NpcIds),
                MirrorNpcIds = new HashSet<int>(dto.MirrorNpcIds ?? []),
                VisitorsMarkItemId = dto.VisitorsMarkItemId > 0 ? dto.VisitorsMarkItemId : 8064,
                FadedVisitorsMarkItemId = dto.FadedVisitorsMarkItemId > 0 ? dto.FadedVisitorsMarkItemId : 8065,
                PagansMarkItemId = dto.PagansMarkItemId > 0 ? dto.PagansMarkItemId : 8067,
                DoorCloseMs = dto.DoorCloseMs > 0 ? dto.DoorCloseMs : 10_000,
                RoseGateDoorId = dto.Doors?.RoseGate ?? 19_160_001,
                InnerGateDoorIds = inner,
                MirrorTeleports = mirrors,
                TalkPages = talk
            };
        }
    }

    public readonly record struct PaganTalkPages(string? MissingItemPage, string OkPage);

    public sealed class BaiumEntryRules
    {
        public required int VortexNpcId { get; init; }
        public required int BossNpcId { get; init; }
        public required int BloodedFabricItemId { get; init; }
        public required Point3 TeleportIn { get; init; }

        internal static BaiumEntryRules FromDto(BaiumEntryDto dto, string source) => Parse(dto, source);

        static BaiumEntryRules Parse(BaiumEntryDto dto, string source) => new()
        {
            VortexNpcId = dto.VortexNpcId > 0 ? dto.VortexNpcId : 31_862,
            BossNpcId = dto.BossNpcId > 0 ? dto.BossNpcId : 29_020,
            BloodedFabricItemId = dto.BloodedFabricItemId > 0 ? dto.BloodedFabricItemId : 4295,
            TeleportIn = ReadPoint(dto.TeleportIn, source, "baiumEntry.teleportIn")
        };
    }

    public sealed class FrintezzaEntryRules
    {
        public required int GuideNpcId { get; init; }
        public required int BossNpcId { get; init; }
        public required int ScrollItemId { get; init; }
        public required int MinLevel { get; init; }
        public required int MinParties { get; init; }
        public required int MaxParties { get; init; }
        public required int EntryRadius { get; init; }
        public required int MaxPlayersInside { get; init; }
        public required IReadOnlyList<Point3> InvadeLocations { get; init; }

        internal static FrintezzaEntryRules FromDto(FrintezzaEntryDto dto, string source) => Parse(dto, source);

        static FrintezzaEntryRules Parse(FrintezzaEntryDto dto, string source)
        {
            var locs = new List<Point3>();
            if (dto.InvadeLocations != null)
            {
                int i = 0;
                foreach (var row in dto.InvadeLocations)
                    locs.Add(ReadPoint(row, source, $"frintezzaEntry.invadeLocations[{i++}]"));
            }

            if (locs.Count == 0)
                throw new InvalidDataException($"{source}: frintezzaEntry.invadeLocations missing");

            return new FrintezzaEntryRules
            {
                GuideNpcId = dto.GuideNpcId > 0 ? dto.GuideNpcId : 32_011,
                BossNpcId = dto.BossNpcId > 0 ? dto.BossNpcId : 29_045,
                ScrollItemId = dto.ScrollItemId > 0 ? dto.ScrollItemId : 8073,
                MinLevel = dto.MinLevel > 0 ? dto.MinLevel : 74,
                MinParties = dto.MinParties > 0 ? dto.MinParties : 4,
                MaxParties = dto.MaxParties > 0 ? dto.MaxParties : 5,
                EntryRadius = dto.EntryRadius > 0 ? dto.EntryRadius : 700,
                MaxPlayersInside = dto.MaxPlayersInside > 0 ? dto.MaxPlayersInside : 45,
                InvadeLocations = locs
            };
        }
    }

    public readonly record struct Point3(int X, int Y, int Z);

    public readonly record struct SpreadPoint(int X, int Y, int Z, int Spread);

    static Point3 ReadPoint(PointDto? dto, string source, string path)
    {
        if (dto == null)
            throw new InvalidDataException($"{source}: {path} missing");
        return new Point3(dto.X, dto.Y, dto.Z);
    }

    static SpreadPoint ReadSpread(SpreadPointDto? dto, string source, string path)
    {
        if (dto == null)
            throw new InvalidDataException($"{source}: {path} missing");
        return new SpreadPoint(dto.X, dto.Y, dto.Z, dto.Spread > 0 ? dto.Spread : 1);
    }

    internal sealed class ToIVortexDto
    {
        public List<int>? NpcIds { get; set; }
        public int TradeAdena { get; set; }
        public Dictionary<string, int>? Stones { get; set; }
        public List<ToIFloorDto>? Floors { get; set; }
    }

    internal sealed class ToIFloorDto
    {
        public int Floor { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        public int Z { get; set; }
        public int StoneItemId { get; set; }
    }

    internal sealed class EchoCrystalsDto
    {
        public List<int>? NpcIds { get; set; }
        public int CostAdena { get; set; }
        public List<EchoScoreDto>? Scores { get; set; }
    }

    internal sealed class EchoScoreDto
    {
        public int ScoreItemId { get; set; }
        public int CrystalItemId { get; set; }
        public string? OkPage { get; set; }
        public string? NoAdenaPage { get; set; }
        public string? NoScorePage { get; set; }
    }

    internal sealed class ValakasTeleporterDto
    {
        public List<int>? NpcIds { get; set; }
        public int BossNpcId { get; set; }
        public int FloatingStoneItemId { get; set; }
        public int MaxLairPlayers { get; set; }
        public PointDto? HallOfFlames { get; set; }
        public SpreadPointDto? LairTeleport { get; set; }
        public SpreadPointDto? LairExit { get; set; }
        public Dictionary<string, int>? Doors { get; set; }
    }

    internal sealed class PaganTeleporterDto
    {
        public List<int>? NpcIds { get; set; }
        public List<int>? MirrorNpcIds { get; set; }
        public int VisitorsMarkItemId { get; set; }
        public int FadedVisitorsMarkItemId { get; set; }
        public int PagansMarkItemId { get; set; }
        public int DoorCloseMs { get; set; }
        public PaganDoorsDto? Doors { get; set; }
        public Dictionary<string, PointDto>? MirrorTeleports { get; set; }
        public Dictionary<string, PaganTalkDto>? TalkPages { get; set; }
    }

    internal sealed class PaganDoorsDto
    {
        public int RoseGate { get; set; }
        public List<int>? InnerGates { get; set; }
    }

    internal sealed class PaganTalkDto
    {
        public string? MissingItem { get; set; }
        public string? Ok { get; set; }
    }

    internal sealed class BaiumEntryDto
    {
        public int VortexNpcId { get; set; }
        public int BossNpcId { get; set; }
        public int BloodedFabricItemId { get; set; }
        public PointDto? TeleportIn { get; set; }
    }

    internal sealed class FrintezzaEntryDto
    {
        public int GuideNpcId { get; set; }
        public int BossNpcId { get; set; }
        public int ScrollItemId { get; set; }
        public int MinLevel { get; set; }
        public int MinParties { get; set; }
        public int MaxParties { get; set; }
        public int EntryRadius { get; set; }
        public int MaxPlayersInside { get; set; }
        public List<PointDto>? InvadeLocations { get; set; }
    }

    internal sealed class PointDto
    {
        public int X { get; set; }
        public int Y { get; set; }
        public int Z { get; set; }
    }

    internal sealed class SpreadPointDto
    {
        public int X { get; set; }
        public int Y { get; set; }
        public int Z { get; set; }
        public int Spread { get; set; }
    }
}