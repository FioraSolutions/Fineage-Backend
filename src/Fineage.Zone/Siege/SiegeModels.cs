using Fineage.Protocol;

namespace Fineage.Zone.Siege;

public enum SiegeStartKind
{
    Started,
    Cancelled,
    AlreadyRunning,
    UnknownCastle
}

public sealed class CastleSiege
{
    internal CastleSiege(CastleTemplate template)
    {
        Id = template.Id;
        Name = template.Name;
        Day = template.Day;
        Hour = template.Hour;
        MaxConcurrent = template.MaxConcurrent;
        TaxPercent = SiegeProtocol.DefaultTaxPercent;
    }

    public int Id { get; }
    public string Name { get; }
    public DayOfWeek Day { get; }
    public int Hour { get; }
    public int MaxConcurrent { get; internal set; }
    public int OwnerClanId { get; internal set; }
    public int TaxPercent { get; internal set; }
    public long SiegeUnixMs { get; internal set; }
    public bool RegistrationClosed { get; internal set; }
    public bool ScheduleAccepted { get; internal set; }
    public bool InProgress { get; internal set; }
    public long EndsUnixMs { get; internal set; }

    /// <summary>
    /// Mobius <c>Castle._isFirstMidVictory</c>: false when the siege starts, true from the first mid victory (an
    /// attacking clan takes the castle while the siege keeps running) until the siege ends. Attackers are temporary
    /// allies only while it is false; afterwards they may fight each other.
    /// <para>
    /// Mobius keeps this in memory only — it is not saved to the database, so a zone restart mid-siege starts the
    /// flag at false again exactly like <c>Siege.loadSiegeClan</c>. It is deliberately not part of
    /// <see cref="CastleSave"/> for the same reason.
    /// </para>
    /// </summary>
    public bool FirstMidVictory { get; internal set; }
    /// <summary>Mobius <c>castle.treasury</c>: shop / gatekeeper tax and the lord's deposits.</summary>
    public long Treasury { get; internal set; }
    /// <summary>Mobius <c>castle_doorupgrade</c>: door id → HP ratio (2 / 3 / 5). Reset when the castle changes hands.</summary>
    public Dictionary<int, int> DoorUpgrades { get; } = [];
    /// <summary>Mercenary ticket posts (<c>castle_siege_guards</c> isHired = 1).</summary>
    public List<HiredSiegeGuard> HiredGuards { get; } = [];
    internal List<SiegeRegistration> Registrations { get; } = [];
}

public sealed class SiegeRegistration
{
    public SiegeRegistration(int clanId, int side)
    {
        ClanId = clanId;
        Side = side;
    }

    public int ClanId { get; }
    public int Side { get; set; }
}

public readonly record struct SiegeRequester(int CharacterId);

public sealed class SiegeClanInfo
{
    public int Id { get; init; }
    public int Level { get; init; }
    public int LeaderId { get; init; }
    public long DissolvingExpiryUnixMs { get; init; }
}

public sealed record SiegeList(
    int CastleId,
    string Name,
    int OwnerClanId,
    int TaxPercent,
    long SiegeUnixMs,
    long RegistrationDeadlineUnixMs,
    bool RegistrationClosed,
    bool InProgress,
    long EndsUnixMs,
    IReadOnlyList<SiegeListClan> Clans);

public readonly record struct SiegeListClan(int ClanId, int Side);
