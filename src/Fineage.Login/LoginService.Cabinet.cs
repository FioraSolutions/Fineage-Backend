using Fineage.Accounts;
using Fineage.Game;
using Fineage.Login.Cabinet;
using Fineage.Net.Host;

namespace Fineage.Login;

public sealed partial class LoginService
{
    readonly GameData _gameData;
    readonly CabinetItemCatalog _cabinetItems;
    readonly CabinetAccountRateLimiter _cabinetRateLimiter;

    public LoginResult<CabinetCharactersResponse> CabinetListCharacters(
        string? authorizationHeader,
        string? deviceId,
        string? claimedAccount)
    {
        if (!TryAuthorizeCabinet(authorizationHeader, deviceId, claimedAccount, out string account, out LoginResult<CabinetCharactersResponse>? denied))
            return denied!;

        IReadOnlyList<CharacterRecord> rows = _store.ListCharactersReadOnly(account);
        var summaries = new CabinetCharacterSummary[rows.Count];
        for (int i = 0; i < rows.Count; i++)
        {
            CharacterRecord row = rows[i];
            summaries[i] = CabinetProjection.ToSummary(row, _store.IsCharacterInSession(row.Id), _time.GetUtcNow());
        }

        return LoginResult<CabinetCharactersResponse>.Success(new CabinetCharactersResponse(summaries));
    }

    public LoginResult<CabinetInventoryResponse> CabinetGetInventory(
        string? authorizationHeader,
        string? deviceId,
        string? claimedAccount,
        int characterId)
    {
        if (!TryAuthorizeCabinet(authorizationHeader, deviceId, claimedAccount, out string account, out LoginResult<CabinetInventoryResponse>? denied))
            return denied!;

        CharacterRecord? character = _store.FindCharacterReadOnly(account, characterId);
        if (character == null)
            return LoginResult<CabinetInventoryResponse>.Fail("not_found", "Character was not found.");

        return LoginResult<CabinetInventoryResponse>.Success(CabinetProjection.ToInventory(character, _cabinetItems));
    }

    bool TryAuthorizeCabinet<T>(
        string? authorizationHeader,
        string? deviceId,
        string? claimedAccount,
        out string account,
        out LoginResult<T>? denied)
    {
        denied = null;
        account = "";
        DeviceTokenValidator.Result auth = _webTokenValidator.AuthenticateWeb(authorizationHeader, deviceId, claimedAccount);
        if (auth.Kind == DeviceTokenValidator.Outcome.Banned)
        {
            denied = LoginResult<T>.Fail("account_banned", auth.BanMessage ?? "This account is banned from login.");
            return false;
        }

        if (auth.Kind != DeviceTokenValidator.Outcome.Authorized || string.IsNullOrEmpty(auth.Account))
        {
            denied = LoginResult<T>.Fail(DeviceTokenValidator.UnauthorizedErrorCode, "Unauthorized.");
            return false;
        }

        account = auth.Account;
        if (!_cabinetRateLimiter.TryConsume(account))
        {
            denied = LoginResult<T>.Fail("rate_limited", "Too many cabinet requests.");
            return false;
        }

        return true;
    }
}