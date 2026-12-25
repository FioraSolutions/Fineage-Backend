using Fineage.Accounts;
using Fineage.Protocol;

namespace Fineage.Login;

public sealed partial class LoginService
{
    static LoginResult<T> FromLobby<T>(LobbyResult<T> result) =>
        result.Ok
            ? LoginResult<T>.Success(result.Value!)
            : LoginResult<T>.Fail(result.Code, result.Message);

    public LoginResult<CharacterRecord> CreateHuman(
        string account,
        string name,
        int classId,
        int race = 0,
        int sex = 0,
        int hairStyle = 0,
        int hairColor = 0,
        int face = 0) =>
        FromLobby(_lobby.CreateHuman(account, name, classId, race, sex, hairStyle, hairColor, face));

    public LoginResult<IReadOnlyList<CharacterRecord>> List(string account) => FromLobby(_lobby.List(account));

    public LoginResult<HandoffTicket> Select(string account, int characterId, string? name = null, int slot = -1) =>
        FromLobby(_lobby.Select(account, characterId, name, slot));

    public LoginResult<CharacterDeleteOutcome> Delete(string account, int slot = -1, int characterId = 0) =>
        FromLobby(_lobby.Delete(account, slot, characterId));

    public LoginResult<CharacterRestoreOutcome> RestoreOutcome(string account, int slot = -1, int characterId = 0) =>
        FromLobby(_lobby.Restore(account, slot, characterId));

    public LoginResult<IReadOnlyList<CharacterRecord>> Restore(string account, int slot = -1, int characterId = 0)
    {
        var result = RestoreOutcome(account, slot, characterId);
        return result.Ok
            ? LoginResult<IReadOnlyList<CharacterRecord>>.Success(result.Value!.Characters)
            : LoginResult<IReadOnlyList<CharacterRecord>>.Fail(result.Code, result.Message);
    }

    public static int LastPlayedId(IReadOnlyList<CharacterRecord> characters) =>
        LobbyRoster.LastPlayedId(characters);

    public LoginResult<HandoffTicket> Play(string account, string password, string name, int classId)
    {
        LoginResult<string> session = _store.AccountExists(account)
            ? Login(account, password, LoginCliPeer.Loopback)
            : Register(account, password);
        if (!session.Ok || session.Value == null)
            return session.Forward<HandoffTicket>();

        string canonical = session.Value;
        var existing = _store.FindByName(canonical, name);
        if (existing == null)
        {
            var created = CreateHuman(canonical, name, classId);
            if (!created.Ok || created.Value == null)
                return created.Forward<HandoffTicket>();
            existing = created.Value;
        }
        else if (existing.ClassId != classId)
        {
            return LoginResult<HandoffTicket>.Fail(
                "class_mismatch",
                "That character already exists with a different class.");
        }

        return Select(canonical, existing.Id);
    }
}