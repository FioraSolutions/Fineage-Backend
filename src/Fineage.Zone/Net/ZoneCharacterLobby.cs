using Fineage.Accounts;
using Fineage.Zone.World;

namespace Fineage.Zone.Net;

/// <summary>
/// Composition-root helper: zone lobby uses the world's catalog and login-aligned policy.
/// Zone is the ledger writer; create stores the kit in the character row and first enter journals the grant.
/// </summary>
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
            warn ?? ZoneLog.Warn);
}