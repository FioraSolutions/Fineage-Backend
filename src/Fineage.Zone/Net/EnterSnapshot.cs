using Fineage.Game;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.World;
using EntitySpawnMsg = Fineage.Net.Contract.EntitySpawnMsg;

namespace Fineage.Zone.Net;

/// <summary>Immutable enter burst plan produced on the simulation thread; encoding runs off-thread.</summary>
sealed class EnterSnapshot
{
    internal static EnterSnapshot MinimalEnterSnapshot() => new()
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
/// Every body field the enter burst frames are built from (spawn, stats, user info, item list, skill list).
/// One capture point and one value-equality comparison: <c>ProjectSelf</c> stores <see cref="Of"/> at projection
/// time and <c>CommitEnter</c> compares <c>projected.Body == BodyFingerprint.Of(entity)</c> — no hand-kept
/// field lists in two places to drift apart. Admission may derive these fields (stored HP restore, load-test
/// combat profile, wedding/clan sync); any drift rebuilds the burst from the live body.
/// A player without an inventory at enter is broken state, not a fingerprint of 0: <see cref="Of"/> throws.
/// </summary>
readonly record struct BodyFingerprint(
    int SkillCount,
    int GearSkillCount,
    int FriendCount,
    int AbnormalCount,
    bool Hero,
    bool Noble,
    int ClanId,
    int ClanCrestId,
    int PledgeClass,
    int PartnerId,
    bool Married,
    bool DangerArea,
    float RunSpeed,
    int X,
    int Y,
    int Z,
    int ClassId,
    int Level,
    long Exp,
    long Sp,
    int CurHp,
    int MaxHp,
    int CurMp,
    int MaxMp,
    int CurCp,
    int MaxCp,
    bool Dead,
    int WeaponEnchant,
    int PaperdollHash)
{
    public static BodyFingerprint Of(ZoneEntity entity, bool dangerArea = false, int friendCount = 0)
    {
        var inventory = entity.Inventory
            ?? throw new InvalidOperationException(
                $"enter fingerprint: player {entity.ObjectId} has no inventory");
        int hash = 17;
        unchecked
        {
            foreach (int itemId in InventoryMessages.ItemIds(inventory))
                hash = hash * 31 + itemId;
        }

        return new BodyFingerprint(
            SkillCount: entity.KnownSkills.Count,
            GearSkillCount: entity.GearSkills.Count,
            FriendCount: friendCount,
            AbnormalCount: entity.Abnormals.Count,
            Hero: entity.Hero,
            Noble: entity.Noble,
            ClanId: entity.ClanId,
            ClanCrestId: entity.ClanCrestId,
            PledgeClass: entity.PledgeClass,
            PartnerId: entity.PartnerId,
            Married: entity.Married,
            DangerArea: dangerArea,
            RunSpeed: entity.RunSpeed,
            X: entity.X,
            Y: entity.Y,
            Z: entity.Z,
            ClassId: entity.ClassId,
            Level: entity.Level,
            Exp: entity.Exp,
            Sp: entity.Sp,
            CurHp: entity.CurHp,
            MaxHp: entity.MaxHp,
            CurMp: entity.CurMp,
            MaxMp: entity.MaxMp,
            CurCp: entity.CurCp,
            MaxCp: entity.MaxCp,
            Dead: entity.Dead,
            WeaponEnchant: Math.Min(127, inventory.GetEquipped(PaperdollSlot.RHand)?.EnchantLevel ?? 0),
            PaperdollHash: hash);
    }
}

/// <summary>
/// Self frames built off the simulation thread, plus the <see cref="BodyFingerprint"/> they were built from.
/// CommitEnter rebuilds them whenever admission changed the body, so an insert-time derivation (the load-test
/// combat profile) can never ship the pre-admission body.
/// </summary>
sealed class EnterProjection
{
    public required IReadOnlyList<EnterSelfSlot> Slots { get; init; }
    public required EntitySpawnMsg Remote { get; init; }
    public required BodyFingerprint Body { get; init; }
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