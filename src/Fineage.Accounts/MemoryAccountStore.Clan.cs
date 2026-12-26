using System.Text.Json;
using System.Text.Json.Serialization;
using Fineage.Game;
using Fineage.Game.Quests;

namespace Fineage.Accounts;

public sealed partial class MemoryAccountStore
{
    /// <summary>Loads clan/castle graph from normalized SQL (zone boot without <c>store_snapshot</c>).</summary>
    internal void ImportClanWorldGraph(NormalizedStoreReader.ClanWorldGraph graph)
    {
        using (EnterStore())
        {
            _data.Clans = graph.Clans.Select(clan => ToDto(clan, clan.Id)).ToList();
            _data.Crests = graph.Crests.Select(crest => new CrestDto
            {
                Id = crest.Id,
                Kind = crest.Kind,
                Data = crest.Data
            }).ToList();
            _data.ClanHalls = graph.ClanHalls.Select(CloneHall).ToList();
            if (graph.Castles.Count > 0 || graph.SiegeClans.Count > 0)
            {
                var clanCastleIds = graph.Clans.ToDictionary(c => c.Id, c => c.CastleId);
                _ = SaveSiege(graph.Castles, graph.SiegeClans, clanCastleIds);
            }

            _data.ManorProduction = graph.ManorProduction.ToList();
            _data.ManorProcure = graph.ManorProcure.ToList();
            _data.SiegableClanHalls = graph.SiegableClanHalls.Select(CloneSiegableHall).ToList();
            if (graph.NextClanId > _data.NextClanId)
                _data.NextClanId = graph.NextClanId;
            if (graph.NextCrestId > _data.NextCrestId)
                _data.NextCrestId = graph.NextCrestId;
        }
    }

    public IReadOnlyList<ClanRecord> ListClans()
    {
        using (EnterStore())
            return _data.Clans.Select(ToClan).ToArray();
    }

    public ClanRecord? FindClan(int clanId)
    {
        using (EnterStore())
        {
            var clan = _data.Clans.FirstOrDefault(c => c.Id == clanId);
            return clan == null ? null : ToClan(clan);
        }
    }

    public ClanRecord? FindClanByName(string name)
    {
        using (EnterStore())
        {
            var clan = FindClanDto(name);
            return clan == null ? null : ToClan(clan);
        }
    }

    /// <summary>Undo <see cref="InsertClan"/> when the SQL mirror failed (memory-only; does not emit snapshot).</summary>
    internal bool RevertClanCreation(int clanId, CharacterClanState leader)
    {
        using (EnterStore())
        {
            int index = _data.Clans.FindIndex(c => c.Id == clanId);
            if (index < 0)
                return false;
            _data.Clans.RemoveAt(index);
            var character = FindCharacter(leader.Account, leader.CharacterId);
            if (character != null)
                ApplyClanState(character, leader with { ClanId = 0 });
            bool previous = EmitSnapshots;
            EmitSnapshots = false;
            try
            {
                Save();
            }
            finally
            {
                EmitSnapshots = previous;
            }

            return true;
        }
    }

    public ClanRecord? InsertClan(ClanRecord draft, CharacterClanState leader)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(draft.Members);
        if (draft.Members.Count == 0 || string.IsNullOrWhiteSpace(draft.Name))
            return null;

        using (EnterStore())
        {
            if (FindClanDto(draft.Name) != null)
                return null;
            var rows = new List<CharacterDto>(draft.Members.Count);
            foreach (var member in draft.Members)
            {
                var character = FindCharacter(member.Account, member.CharacterId);
                if (character == null)
                    return null;
                rows.Add(character);
            }

            int id = draft.Id > 0 ? draft.Id : _data.NextClanId++;
            if (draft.Id > 0 && id >= _data.NextClanId)
                _data.NextClanId = id + 1;
            var dto = ToDto(draft, id);
            _data.Clans.Add(dto);
            for (int i = 0; i < draft.Members.Count; i++)
            {
                rows[i].ClanId = id;
                if (draft.Members[i].CharacterId != leader.CharacterId)
                    continue;
                rows[i].ClanJoinExpiryUnixMs = leader.JoinExpiryUnixMs;
                rows[i].ClanCreateExpiryUnixMs = leader.CreateExpiryUnixMs;
            }

            Save();
            return ToClan(dto);
        }
    }

    public bool UpdateClan(ClanRecord clan, IReadOnlyList<CharacterClanState> characters)
    {
        ArgumentNullException.ThrowIfNull(clan);
        ArgumentNullException.ThrowIfNull(characters);
        using (EnterStore())
        {
            int index = _data.Clans.FindIndex(c => c.Id == clan.Id);
            if (index < 0)
                return false;
            var rows = new List<CharacterDto>(characters.Count);
            foreach (var state in characters)
            {
                var character = FindCharacter(state.Account, state.CharacterId);
                if (character == null)
                    return false;
                rows.Add(character);
            }

            _data.Clans[index] = ToDto(clan, clan.Id);
            for (int i = 0; i < characters.Count; i++)
                ApplyClanState(rows[i], characters[i]);
            Save();
            return true;
        }
    }

    public bool DeleteClan(int clanId, IReadOnlyList<CharacterClanState> characters)
    {
        ArgumentNullException.ThrowIfNull(characters);
        using (EnterStore())
        {
            int index = _data.Clans.FindIndex(c => c.Id == clanId);
            if (index < 0)
                return false;
            var rows = new List<CharacterDto>(characters.Count);
            foreach (var state in characters)
            {
                var character = FindCharacter(state.Account, state.CharacterId);
                if (character == null)
                    return false;
                rows.Add(character);
            }

            _data.Clans.RemoveAt(index);
            for (int i = 0; i < characters.Count; i++)
                ApplyClanState(rows[i], characters[i]);
            Save();
            return true;
        }
    }

    public IReadOnlyList<CastleSave> ListCastles()
    {
        using (EnterStore())
        {
            return _data.Castles.Select(castle => new CastleSave(
                castle.Id,
                castle.OwnerClanId,
                castle.TaxPercent,
                castle.SiegeUnixMs,
                castle.RegistrationClosed,
                castle.ScheduleAccepted,
                castle.InProgress,
                castle.EndsUnixMs,
                castle.Treasury,
                castle.DoorUpgrades is { Count: > 0 } doors ? new Dictionary<int, int>(doors) : null,
                castle.HiredGuards is { Count: > 0 } guards
                    ? guards.Select(g => new HiredSiegeGuardSave(g.ItemId, g.NpcId, g.X, g.Y, g.Z, g.Heading, g.GroundObjectId)).ToArray()
                    : null)).ToArray();
        }
    }

    public IReadOnlyList<SiegeClanSave> ListSiegeClans()
    {
        using (EnterStore())
        {
            return _data.SiegeClans.Select(row => new SiegeClanSave(row.CastleId, row.ClanId, row.Side)).ToArray();
        }
    }

    public StoredPet? FindPet(int controlObjectId)
    {
        using (EnterStore())
            return _data.Pets.FirstOrDefault(p => p.ControlObjectId == controlObjectId);
    }

    public bool SavePet(StoredPet pet)
    {
        ArgumentNullException.ThrowIfNull(pet);
        if (pet.ControlObjectId <= 0 || pet.NpcId <= 0 || pet.Level <= 0 || pet.Exp < 0)
            return false;
        using (EnterStore())
        {
            var copy = pet with { Name = pet.Name ?? "", Items = (pet.Items ?? []).ToArray() };
            int index = _data.Pets.FindIndex(p => p.ControlObjectId == pet.ControlObjectId);
            if (index >= 0)
                _data.Pets[index] = copy;
            else
                _data.Pets.Add(copy);
            foreach (var item in copy.Items)
            {
                if (item.ObjectId >= _data.NextItemObjectId)
                    _data.NextItemObjectId = item.ObjectId + 1;
            }
            Save();
            return true;
        }
    }

    public bool DeletePet(int controlObjectId)
    {
        using (EnterStore())
        {
            if (_data.Pets.RemoveAll(p => p.ControlObjectId == controlObjectId) == 0)
                return false;
            Save();
            return true;
        }
    }

    public bool PetNameExists(string name, int npcId, int exceptControlObjectId)
    {
        if (string.IsNullOrEmpty(name) || npcId <= 0)
            return false;
        using (EnterStore())
        {
            return _data.Pets.Any(p =>
                p.ControlObjectId != exceptControlObjectId
                && p.NpcId == npcId
                && string.Equals(p.Name, name, StringComparison.Ordinal));
        }
    }

    public IReadOnlyList<ManorProductionSave> ListManorProduction()
    {
        using (EnterStore())
            return _data.ManorProduction.ToArray();
    }

    public IReadOnlyList<ManorProcureSave> ListManorProcure()
    {
        using (EnterStore())
            return _data.ManorProcure.ToArray();
    }

    public bool SaveManor(IReadOnlyList<ManorProductionSave> production, IReadOnlyList<ManorProcureSave> procure)
    {
        ArgumentNullException.ThrowIfNull(production);
        ArgumentNullException.ThrowIfNull(procure);
        using (EnterStore())
        {
            if (production.Any(p => p.CastleId <= 0 || p.SeedId <= 0 || p.Amount < 0 || p.Price < 0) ||
                procure.Any(p => p.CastleId <= 0 || p.CropId <= 0 || p.Amount < 0 || p.Price < 0))
                return false;
            _data.ManorProduction = production.ToList();
            _data.ManorProcure = procure.ToList();
            Save();
            return true;
        }
    }

    public bool SaveSiege(IReadOnlyList<CastleSave> castles, IReadOnlyList<SiegeClanSave> clans, IReadOnlyDictionary<int, int> clanCastleIds)
    {
        ArgumentNullException.ThrowIfNull(castles);
        ArgumentNullException.ThrowIfNull(clans);
        ArgumentNullException.ThrowIfNull(clanCastleIds);
        using (EnterStore())
        {
            var ids = new HashSet<int>();
            foreach (var castle in castles)
            {
                if (castle.Id <= 0 || !ids.Add(castle.Id))
                    return false;
            }

            var pairs = new HashSet<(int CastleId, int ClanId)>();
            foreach (var row in clans)
            {
                if (!ids.Contains(row.CastleId) || row.ClanId <= 0 || !pairs.Add((row.CastleId, row.ClanId)))
                    return false;
            }

            _data.Castles = castles.Select(castle => new CastleDto
            {
                Id = castle.Id,
                OwnerClanId = castle.OwnerClanId,
                TaxPercent = castle.TaxPercent,
                SiegeUnixMs = castle.SiegeUnixMs,
                RegistrationClosed = castle.RegistrationClosed,
                ScheduleAccepted = castle.ScheduleAccepted,
                InProgress = castle.InProgress,
                EndsUnixMs = castle.EndsUnixMs,
                Treasury = castle.Treasury,
                DoorUpgrades = castle.DoorUpgrades is { Count: > 0 } doors ? new Dictionary<int, int>(doors) : null,
                HiredGuards = castle.HiredGuards is { Count: > 0 } guards
                    ? guards.Select(g => new HiredSiegeGuardDto
                    {
                        ItemId = g.ItemId,
                        NpcId = g.NpcId,
                        X = g.X,
                        Y = g.Y,
                        Z = g.Z,
                        Heading = g.Heading,
                        GroundObjectId = g.GroundObjectId
                    }).ToList()
                    : null
            }).ToList();
            _data.SiegeClans = clans.Select(row => new SiegeClanDto
            {
                CastleId = row.CastleId,
                ClanId = row.ClanId,
                Side = row.Side
            }).ToList();
            foreach (var clan in _data.Clans)
                clan.CastleId = clanCastleIds.TryGetValue(clan.Id, out int castleId) ? castleId : 0;
            Save();
            return true;
        }
    }

    public bool TrySetCharacterClanState(CharacterClanState state)
    {
        using (EnterStore())
        {
            var character = FindCharacter(state.Account, state.CharacterId);
            if (character == null)
                return false;
            ApplyClanState(character, state);
            Save();
            return true;
        }
    }

    static void ApplyClanState(CharacterDto character, CharacterClanState state)
    {
        character.ClanId = state.ClanId;
        character.ClanJoinExpiryUnixMs = state.JoinExpiryUnixMs;
        character.ClanCreateExpiryUnixMs = state.CreateExpiryUnixMs;
    }

    static ClanDto ToDto(ClanRecord clan, int id) => new()
    {
        Id = id,
        Name = clan.Name,
        Level = clan.Level,
        LeaderId = clan.LeaderId,
        CrestId = clan.CrestId,
        DissolvingExpiryUnixMs = clan.DissolvingExpiryUnixMs,
        CharPenaltyExpiryUnixMs = clan.CharPenaltyExpiryUnixMs,
        CastleId = clan.CastleId,
        Skills = clan.Skills is { Count: > 0 }
            ? clan.Skills.ToDictionary(pair => pair.Key, pair => pair.Value)
            : null,
        Details = clan.Details?.Clone(),
        Members = clan.Members.Select(member => new ClanMemberDto
        {
            CharacterId = member.CharacterId,
            Account = member.Account,
            Name = member.Name,
            ClassId = member.ClassId,
            Level = member.Level,
            PledgeType = member.PledgeType
        }).ToList()
    };

    static ClanRecord ToClan(ClanDto clan) => new(
        clan.Id,
        clan.Name,
        clan.Level,
        clan.LeaderId,
        clan.CrestId,
        clan.DissolvingExpiryUnixMs,
        clan.CharPenaltyExpiryUnixMs,
        clan.Members.Select(member => new ClanMemberRecord(
            member.CharacterId,
            member.Account,
            member.Name,
            member.ClassId,
            member.Level,
            member.PledgeType)).ToArray(),
        clan.CastleId,
        clan.Skills is { Count: > 0 }
            ? new Dictionary<int, int>(clan.Skills)
            : null,
        clan.Details?.Clone());

    public CrestSave? InsertCrest(int kind, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        using (EnterStore())
        {
            _data.Crests ??= [];
            if (_data.NextCrestId < 1)
                _data.NextCrestId = 1;
            int id = _data.NextCrestId++;
            _data.Crests.Add(new CrestDto { Id = id, Kind = kind, Data = data.ToArray() });
            Save();
            return new CrestSave(id, kind, data.ToArray());
        }
    }

    public CrestSave? FindCrest(int crestId)
    {
        using (EnterStore())
        {
            var dto = _data.Crests?.FirstOrDefault(c => c.Id == crestId);
            return dto == null ? null : new CrestSave(dto.Id, dto.Kind, dto.Data.ToArray());
        }
    }

    public IReadOnlyList<CrestSave> ListCrests()
    {
        using (EnterStore())
            return (_data.Crests ?? []).Select(dto => new CrestSave(dto.Id, dto.Kind, dto.Data.ToArray())).ToArray();
    }

    public bool DeleteCrest(int crestId)
    {
        using (EnterStore())
        {
            int removed = _data.Crests?.RemoveAll(c => c.Id == crestId) ?? 0;
            if (removed > 0)
                Save();
            return removed > 0;
        }
    }

    public IReadOnlyList<ClanHallSave> ListClanHalls()
    {
        using (EnterStore())
            return (_data.ClanHalls ?? []).Select(CloneHall).ToArray();
    }

    public bool SaveClanHalls(IReadOnlyList<ClanHallSave> halls)
    {
        ArgumentNullException.ThrowIfNull(halls);
        using (EnterStore())
        {
            _data.ClanHalls = halls.Select(CloneHall).ToList();
            Save();
            return true;
        }
    }

    public IReadOnlyList<SiegableClanHallSave> ListSiegableClanHalls()
    {
        using (EnterStore())
            return (_data.SiegableClanHalls ?? []).Select(CloneSiegableHall).ToArray();
    }

    public bool SaveSiegableClanHalls(IReadOnlyList<SiegableClanHallSave> halls)
    {
        ArgumentNullException.ThrowIfNull(halls);
        using (EnterStore())
        {
            _data.SiegableClanHalls = halls.Select(CloneSiegableHall).ToList();
            Save();
            return true;
        }
    }

    static SiegableClanHallSave CloneSiegableHall(SiegableClanHallSave hall) => new(
        hall.Id,
        hall.OwnerClanId,
        hall.NextSiegeUnixMs,
        hall.RegistrationClosed,
        hall.InProgress,
        hall.EndsUnixMs,
        hall.Attackers?.ToArray(),
        hall.PendingWinnerClanId);

    static ClanHallSave CloneHall(ClanHallSave hall) => new()
    {
        Id = hall.Id,
        OwnerClanId = hall.OwnerClanId,
        PaidUntilUnixMs = hall.PaidUntilUnixMs,
        AuctionEndUnixMs = hall.AuctionEndUnixMs,
        StartingBid = hall.StartingBid,
        Bids = hall.Bids.Select(bid => new ClanHallBidSave
        {
            ClanId = bid.ClanId,
            BidderName = bid.BidderName,
            Amount = bid.Amount,
            TimeUnixMs = bid.TimeUnixMs
        }).ToList(),
        Functions = hall.Functions.Select(fn => new ClanHallFunctionSave
        {
            Type = fn.Type,
            Level = fn.Level,
            Lease = fn.Lease,
            EndUnixMs = fn.EndUnixMs
        }).ToList(),
        DecoFront = hall.DecoFront,
        DecoCurtains = hall.DecoCurtains
    };

    public bool TrySetCharacterTitle(string account, int characterId, AccountSessionFence fence, string title) =>
        TryMutateCharacter(account, characterId, fence, character => character.Title = title ?? "");
}
