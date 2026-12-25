using Fineage.Accounts;
using Fineage.Net.Contract;

namespace Fineage.Net.Host;

/// <summary>Shared login and zone lobby delete/restore ack payloads.</summary>
public static class LobbyWireResponses
{
    public static DeleteResultMsg DeleteFailed(string code, string message, int slot, int characterId) => new()
    {
        Ok = false,
        Code = code,
        Message = message,
        Slot = slot,
        CharacterId = characterId
    };

    public static DeleteResultMsg DeleteSucceeded(CharacterDeleteOutcome outcome) => new()
    {
        Ok = true,
        Slot = outcome.Slot,
        CharacterId = outcome.CharacterId
    };

    public static DeleteResultMsg RestoreSucceeded(CharacterRestoreOutcome outcome) => new()
    {
        Ok = true,
        Slot = outcome.Slot,
        CharacterId = outcome.CharacterId
    };
}