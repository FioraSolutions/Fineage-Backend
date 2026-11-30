using System.Runtime.CompilerServices;
using System.Text.Json;
using Fineage.Agent.Contracts;
using Fineage.Zone.Observation;

namespace Fineage.Agent.Observation;

/// <summary>
/// Maps an immutable Zone snapshot to a bounded <see cref="AgentObservation"/> off the
/// simulation thread. Enforces entity and payload limits by paging, never by silent truncation.
/// </summary>
public static class AgentObservationProjector
{
    /// <summary>
    /// Snapshot-derived values that do not depend on the caller: the contract entity rows and the
    /// details block. A snapshot is immutable and is read by every agent bound to the character, so
    /// rebuilding these per projection made N observers re-convert the same knownlist and re-serialize
    /// the same details, which the GC then collected on the tick. Cached per snapshot instance and
    /// dropped with it, so a new tick's snapshot starts clean.
    /// </summary>
    static readonly ConditionalWeakTable<ZoneObservationSnapshot, Derived> Cache = new();

    sealed class Derived
    {
        public Derived(ZoneObservationSnapshot snapshot)
        {
            Entities = new ObservedEntity[snapshot.Visible.Length];
            for (int i = 0; i < Entities.Length; i++)
                Entities[i] = ToObserved(snapshot.Visible[i]);
            FullDetails = BuildDetails(snapshot, includeInventory: true, includeQuests: true);
            SlimDetails = BuildDetails(snapshot, includeInventory: false, includeQuests: false);
        }

        public ObservedEntity[] Entities { get; }
        public JsonElement FullDetails { get; }
        public JsonElement SlimDetails { get; }
    }

    public static AgentObservationResult Project(
        ZoneObservationSnapshot snapshot,
        CharacterId characterId,
        CorrelationId correlationId,
        AgentObservationQuery? query = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        query ??= AgentObservationQuery.Default;
        if (query.PageOffset < 0)
            return AgentObservationResult.Refuse(AgentRefusalCodes.InvalidContract, "PageOffset must be >= 0.");

        var filtered = new List<int>(snapshot.Visible.Length);
        string? kind = string.IsNullOrWhiteSpace(query.Kind) ? null : query.Kind.Trim();
        for (int i = 0; i < snapshot.Visible.Length; i++)
        {
            if (kind is not null && !string.Equals(snapshot.Visible[i].Kind, kind, StringComparison.OrdinalIgnoreCase))
                continue;
            filtered.Add(i);
        }

        int totalVisible = filtered.Count;
        if (query.PageOffset > totalVisible)
        {
            return AgentObservationResult.Refuse(
                AgentRefusalCodes.InvalidContract,
                $"PageOffset {query.PageOffset} is past the {totalVisible} visible entities.");
        }

        Derived derived = Cache.GetValue(snapshot, static s => new Derived(s));
        var version = new SnapshotVersion(snapshot.Tick);
        var self = new ObservedSelf(snapshot.Self.ObjectId, snapshot.Self.X, snapshot.Self.Y, snapshot.Self.Z, snapshot.Self.Heading);
        JsonElement fullDetails = derived.FullDetails;
        int take = Math.Min(AgentObservation.MaxEntities, totalVisible - query.PageOffset);

        // Convert the candidate page once. The old loop re-converted every entity on every shrink
        // attempt, so a wide scene allocated megabytes per projection and starved the tick with GC.
        var page = new ObservedEntity[take];
        for (int i = 0; i < take; i++)
            page[i] = derived.Entities[filtered[query.PageOffset + i]];

        // Payload bytes grow with the entity count, so the largest page that fits is a monotonic
        // boundary: binary search it instead of walking 128, 127, 126, ... down to the answer.
        int low = 0, high = take;
        AgentObservation? best = null;
        string? lastLimit = null;
        while (low <= high)
        {
            int attempt = low + ((high - low) / 2);
            if (TryCreate(attempt) is { } observation)
            {
                best = observation;
                low = attempt + 1;
            }
            else
            {
                high = attempt - 1;
            }
        }

        if (best is null)
        {
            // Even an empty page with slim details is over the byte cap; the details block alone is too big.
            return AgentObservationResult.Refuse(
                AgentRefusalCodes.ObservationLimit,
                lastLimit ?? "Observation exceeded payload limits even with an empty page.");
        }

        return AgentObservationResult.Success(best);

        AgentObservation? TryCreate(int attempt)
        {
            var entities = attempt == take ? page : page[..attempt];
            bool hasMore = query.PageOffset + attempt < totalVisible;
            try
            {
                return AgentObservation.Create(
                    version,
                    correlationId,
                    characterId,
                    self,
                    entities,
                    // The empty page drops the inventory/quest detail block so a fat details payload
                    // still yields a usable (if empty) page rather than a refusal.
                    attempt == 0 ? derived.SlimDetails : fullDetails,
                    cursor: AgentCursor.Create(version, hasMore ? (query.PageOffset + attempt).ToString() : null),
                    totalVisible: totalVisible,
                    pageOffset: query.PageOffset,
                    hasMore: hasMore);
            }
            catch (AgentContractException ex) when (ex.Code == AgentRefusalCodes.ObservationLimit)
            {
                lastLimit = ex.Message;
                return null;
            }
        }
    }

    static ObservedEntity ToObserved(ZoneObservedEntity entity)
    {
        var attributes = new Dictionary<string, object?>
        {
            ["name"] = new { text = entity.Name, untrusted = true, role = "data" },
            ["heading"] = entity.Heading,
            ["level"] = entity.Level,
            ["classId"] = entity.ClassId,
            ["hp"] = new { cur = entity.CurHp, max = entity.MaxHp },
            ["mp"] = new { cur = entity.CurMp, max = entity.MaxMp },
            ["cp"] = new { cur = entity.CurCp, max = entity.MaxCp }
        };
        JsonElement attrs = JsonSerializer.SerializeToElement(attributes);
        // ObservedEntity caps names at 64 characters (ContractValidation.MaxNameLength).
        string? name = entity.Name;
        if (name is { Length: > 64 })
            name = name[..64];
        return new ObservedEntity(entity.ObjectId, entity.Kind, entity.X, entity.Y, entity.Z, name, attrs);
    }

    static JsonElement BuildDetails(ZoneObservationSnapshot snapshot, bool includeInventory, bool includeQuests)
    {
        object? inventory = null;
        if (includeInventory)
        {
            inventory = new
            {
                total = snapshot.InventoryTotal,
                hasMore = snapshot.Inventory.Length < snapshot.InventoryTotal,
                items = snapshot.Inventory.Select(item => new
                {
                    objectId = item.ObjectId,
                    itemId = item.ItemId,
                    count = item.Count,
                    enchantLevel = item.EnchantLevel,
                    equippedSlot = item.EquippedSlot,
                    name = new { text = item.Name, untrusted = true, role = "data" }
                }).ToArray()
            };
        }

        object? quests = null;
        if (includeQuests)
        {
            quests = new
            {
                completedCount = snapshot.QuestsCompletedCount,
                hasMore = false,
                active = snapshot.Quests.Select(q => new
                {
                    questId = q.QuestId,
                    state = q.State,
                    cond = q.Cond,
                    name = new { text = q.Name, untrusted = true, role = "data" }
                }).ToArray()
            };
        }

        object? party = snapshot.Party is { } p
            ? new
            {
                inParty = true,
                partyId = p.PartyId,
                leaderObjectId = p.LeaderObjectId,
                members = p.Members.Select(m => new
                {
                    objectId = m.ObjectId,
                    level = m.Level,
                    classId = m.ClassId,
                    name = new { text = m.Name, untrusted = true, role = "data" }
                }).ToArray()
            }
            : new { inParty = false };

        var payload = new
        {
            capturedAtUnixMs = snapshot.CapturedAtUnixMs,
            hp = new { cur = snapshot.Self.CurHp, max = snapshot.Self.MaxHp },
            mp = new { cur = snapshot.Self.CurMp, max = snapshot.Self.MaxMp },
            cp = new { cur = snapshot.Self.CurCp, max = snapshot.Self.MaxCp },
            level = snapshot.Self.Level,
            classId = snapshot.Self.ClassId,
            name = new { text = snapshot.Self.Name, untrusted = true, role = "data" },
            inventory,
            quests,
            party,
            activeOperation = snapshot.ActiveOperation
        };
        return JsonSerializer.SerializeToElement(payload);
    }
}
