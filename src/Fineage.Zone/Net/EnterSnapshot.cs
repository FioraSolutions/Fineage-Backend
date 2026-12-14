using Fineage.Net.Contract;
using Fineage.Protocol;
using EntitySpawnMsg = Fineage.Net.Contract.EntitySpawnMsg;

namespace Fineage.Zone.Net;

/// <summary>Immutable enter burst plan produced on the simulation thread; encoding runs off-thread.</summary>
sealed class EnterSnapshot
{
    internal static EnterSnapshot ForTestEnter() => new()
    {
        SessionObjectId = 0,
        Self = [],
        SelfRemoteSpawn = new EntitySpawnMsg(),
        SelfRemoteFollowUps = [],
        Known = [],
        PeerFanout = []
    };

    public int SessionObjectId { get; init; }
    public required IReadOnlyList<EnterSelfSlot> Self { get; init; }
    public required EntitySpawnMsg SelfRemoteSpawn { get; init; }
    /// <summary>The entrant's live presence state, sent to existing peers just as it is on the later move diff path.</summary>
    public required IReadOnlyList<PresenceWireSlot> SelfRemoteFollowUps { get; init; }
    public required IReadOnlyList<KnownPresenceSlot> Known { get; init; }
    public required IReadOnlyList<PeerFanoutSlot> PeerFanout { get; init; }
    public int KnownEntityCount { get; init; }
    public int KnownPlayerCount { get; init; }
}

/// <summary>One self-connection frame before NetCodec (or pre-built wire bytes for relation-only slots).</summary>
readonly record struct EnterSelfSlot(ushort Opcode, object? Message, byte[]? Payload = null);

/// <summary>
/// Self frames built off the simulation thread, plus the body fields they were built from.
/// CommitEnter rebuilds them whenever world admission changed one of those fields — the fingerprint covers
/// every body field the burst frames read (spawn, stats, user info, item list, skill list), so an insert-time
/// derivation (the load-test combat profile) can never ship the pre-admission body.
/// </summary>
sealed class EnterProjection
{
    public required IReadOnlyList<EnterSelfSlot> Slots { get; init; }
    public required EntitySpawnMsg Remote { get; init; }
    public required int SkillCount { get; init; }
    public required bool Hero { get; init; }
    public required bool Noble { get; init; }
    public required int ClanId { get; init; }
    public required int ClanCrestId { get; init; }
    public required int PledgeClass { get; init; }
    public required int PartnerId { get; init; }
    public required bool Married { get; init; }
    public required bool DangerArea { get; init; }
    public required float RunSpeed { get; init; }
    public required int X { get; init; }
    public required int Y { get; init; }
    public required int Z { get; init; }
    // Body fields the spawn/stats/item frames are built from; admission may derive them (class, level, vitals,
    // inventory contents, weapon enchant). Any drift rebuilds the burst in CommitEnter.
    public required int ClassId { get; init; }
    public required int Level { get; init; }
    public required long Exp { get; init; }
    public required long Sp { get; init; }
    public required int CurHp { get; init; }
    public required int MaxHp { get; init; }
    public required int CurMp { get; init; }
    public required int MaxMp { get; init; }
    public required int CurCp { get; init; }
    public required int MaxCp { get; init; }
    public required bool Dead { get; init; }
    public required int WeaponEnchant { get; init; }
    public required int PaperdollHash { get; init; }
}

/// <summary>One entity on the joiner's knownlist at commit time.</summary>
sealed class KnownPresenceSlot
{
    public int SourceObjectId { get; init; }
    public bool GroundItem { get; init; }
    public DropItemNetMsg? Drop { get; init; }
    public EntitySpawnMsg? Spawn { get; init; }
    public NpcPresenceCapture? Npc { get; init; }
    public EntityKindNet Kind { get; init; }
    public IReadOnlyList<PresenceWireSlot> FollowUps { get; init; } = [];
    public byte[]? RelationToEntrant { get; init; }
}

readonly record struct PresenceWireSlot(ushort Opcode, object? Message, byte[]? Payload = null);

readonly record struct PeerFanoutSlot(int PeerObjectId, byte[]? RelationPayload);