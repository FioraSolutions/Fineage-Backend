using Fineage.Accounts;
using Fineage.Game.Economy;
using Fineage.Zone.World;

namespace Fineage.Zone.Net;

/// <summary>Composition-root helper: zone lobby uses the world's catalog, ledger, and login-aligned policy.</summary>
static class ZoneCharacterLobby
{
    internal static CharacterLobbyService Create(
        ZoneWorld world,
        IAccountStore accounts,
        IHandoffStore handoff,
        TimeProvider time,
        Action<string>? warn = null) =>
        new(
            accounts,
            handoff,
            time,
            CharacterCreateOptions.FromEnvironment(),
            CharacterRules.DeleteAfterDays,
            world.Game,
            warn ?? ZoneLog.Warn,
            world.Ledger,
            world.LedgerSequence);
}