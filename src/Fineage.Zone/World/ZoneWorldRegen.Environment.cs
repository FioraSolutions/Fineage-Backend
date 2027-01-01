using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.SevenSigns;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    const int SiegeRegenFlagRange = 200;

    /// <summary>aCis HP-only siege headquarters boost when not in a festival regen window.</summary>
    double HpSiegeRegenMultiplier(ZoneEntity player)
    {
        if (SiegeClanOf(player) <= 0)
            return 1d;
        int castleId = ActiveSiegeCastle(player.X, player.Y, player.Z);
        if (castleId <= 0 || _siege.ReadBoard.Find(castleId) is not { InProgress: true })
            return 1d;
        if (SiegeSide(SiegeClanOf(player), castleId) != SiegeProtocol.StateAttacker)
            return 1d;
        if (!_siegeRun.TryGetValue(castleId, out var run))
            return 1d;
        if (!run.Flags.TryGetValue(SiegeClanOf(player), out int flagId))
            return 1d;
        if (!_byId.TryGetValue(flagId, out var flag) || flag.Dead || flag.CurHp <= 0)
            return 1d;
        return NpcHtmlProtocol.InRange(player.X, player.Y, player.Z, flag.X, flag.Y, flag.Z, SiegeRegenFlagRange)
            ? 1.5
            : 1d;
    }

    bool FestivalRegenActive(long nowUnixMs)
    {
        var board = _festivalRuntime.Board;
        return board.GlobalFestivalActive || board.FestivalSliceActive(nowUnixMs);
    }

    /// <summary>
    /// aCis <c>calcFestivalRegenModifier</c> when festival is in progress and the player is a participant;
    /// otherwise <c>1.0</c>.
    /// </summary>
    double FestivalRegenMultiplier(ZoneEntity player, long nowUnixMs)
    {
        if (!FestivalRegenActive(nowUnixMs) || !PlayerInFestivalArena(player.ObjectId))
            return 1d;
        if (_party.Of(player.ObjectId) is not { } party)
            return 1d;
        if (_festivalRuntime.Board.OfParty(party.PartyId) is not { } instance)
            return 1d;
        var tier = _festivalCatalog.Tier(instance.TierId);
        var side = _festivalCatalog.Side(tier, instance.Cabal);
        return ZoneRegen.FestivalRegenMultiplier(
            player.X,
            player.Y,
            side.PlayerSpawn.X,
            side.PlayerSpawn.Y);
    }

    /// <summary>HP: festival mult when applicable, else siege ×1.5. MP: festival only.</summary>
    (double Hp, double Mp) PlayerRegenEnvironmentMultipliers(ZoneEntity player, long nowUnixMs)
    {
        double festival = FestivalRegenMultiplier(player, nowUnixMs);
        if (festival != 1d)
            return (festival, festival);
        return (HpSiegeRegenMultiplier(player), 1d);
    }
}