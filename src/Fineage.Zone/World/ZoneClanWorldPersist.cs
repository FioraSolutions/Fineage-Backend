using Fineage.Accounts;

namespace Fineage.Zone.World;

/// <summary>
/// Captures immutable clan-world snapshots on the simulation thread and hands them to <see cref="ClanWorldPersistWorker"/>.
/// </summary>
sealed class ZoneClanWorldPersist(ClanWorldPersistWorker worker)
{
    readonly ClanWorldPersistWorker _worker = worker;

    public bool EnqueueSiege(
        IReadOnlyList<CastleSave> castles,
        IReadOnlyList<SiegeClanSave> siegeClans,
        IReadOnlyDictionary<int, int> clanCastleIds) =>
        _worker.TryEnqueue(new ClanWorldPersistWorker.PersistWork(
            ClanWorldPersistWorker.SiegeCoalesceKey,
            "SaveSiege",
            "clan_world_siege",
            store => store.SaveSiege(castles, siegeClans, clanCastleIds)));

    public bool EnqueueManor(
        IReadOnlyList<ManorProductionSave> production,
        IReadOnlyList<ManorProcureSave> procure) =>
        _worker.TryEnqueue(new ClanWorldPersistWorker.PersistWork(
            ClanWorldPersistWorker.ManorCoalesceKey,
            "SaveManor",
            "clan_world_manor",
            store => store.SaveManor(production, procure)));

    public bool EnqueueChSiege(IReadOnlyList<SiegableClanHallSave> halls) =>
        _worker.TryEnqueue(new ClanWorldPersistWorker.PersistWork(
            ClanWorldPersistWorker.ChSiegeCoalesceKey,
            "SaveSiegableClanHalls",
            "clan_world_ch_siege",
            store => store.SaveSiegableClanHalls(halls)));

    public bool EnqueueClan(ClanRecord clan, IReadOnlyList<CharacterClanState> characters) =>
        _worker.TryEnqueue(new ClanWorldPersistWorker.PersistWork(
            ClanWorldPersistWorker.ClanCoalesceKey(clan.Id),
            $"UpdateClan:{clan.Id}",
            "clan_world_clan",
            store => store.UpdateClan(clan, characters)));
}