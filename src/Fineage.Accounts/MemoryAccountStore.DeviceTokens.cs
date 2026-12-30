using Fineage.Game.Punishment;

namespace Fineage.Accounts;

public sealed partial class MemoryAccountStore
{
    sealed class MemoryDeviceTokenRow
    {
        public required string Account { get; init; }
        public required string DeviceId { get; init; }
        public string? DeviceName { get; set; }
        public required byte[] TokenHash { get; set; }
        public byte[]? PreviousTokenHash { get; set; }
        public required DateTimeOffset IssuedAt { get; set; }
        public required DateTimeOffset ExpiresAt { get; set; }
        public DateTimeOffset? RevokedAt { get; set; }
        public DeviceTokenScope Scope { get; set; } = DeviceTokenScope.Game;
    }

    readonly Dictionary<(string Account, string DeviceId), MemoryDeviceTokenRow> _deviceTokens = new();

    static (string, string) DeviceKey(string account, string deviceId) =>
        (AccountLoginNames.Require(account), deviceId);

    public bool UpsertDeviceToken(
        string account,
        string deviceId,
        string? deviceName,
        byte[] tokenHash,
        DateTimeOffset issuedAt,
        DateTimeOffset expiresAt,
        DeviceTokenScope scope)
    {
        using (EnterStore())
        {
            var key = DeviceKey(account, deviceId);
            if (_deviceTokens.TryGetValue(key, out MemoryDeviceTokenRow? existing))
            {
                existing.TokenHash = tokenHash;
                existing.PreviousTokenHash = null;
                existing.IssuedAt = issuedAt;
                existing.ExpiresAt = expiresAt;
                existing.RevokedAt = null;
                existing.Scope = scope;
                if (deviceName != null)
                    existing.DeviceName = deviceName;
            }
            else
            {
                _deviceTokens[key] = new MemoryDeviceTokenRow
                {
                    Account = key.Item1,
                    DeviceId = key.Item2,
                    DeviceName = deviceName,
                    TokenHash = tokenHash,
                    IssuedAt = issuedAt,
                    ExpiresAt = expiresAt,
                    Scope = scope,
                };
            }

            Save();
            return true;
        }
    }

    public DeviceTokenRotateStatus TryRotateDeviceToken(
        string account,
        string deviceId,
        byte[] presentedHash,
        byte[] newHash,
        DateTimeOffset issuedAt,
        DateTimeOffset expiresAt,
        out DateTimeOffset expiresAtUtc)
    {
        expiresAtUtc = default;
        using (EnterStore())
        {
            var key = DeviceKey(account, deviceId);
            if (!_deviceTokens.TryGetValue(key, out MemoryDeviceTokenRow? row))
                return DeviceTokenRotateStatus.Invalid;
            if (row.Scope != DeviceTokenScope.Game)
                return DeviceTokenRotateStatus.Invalid;
            if (row.RevokedAt != null)
                return DeviceTokenRotateStatus.Revoked;
            if (issuedAt >= row.ExpiresAt)
                return DeviceTokenRotateStatus.Expired;

            if (row.PreviousTokenHash != null && DeviceTokenHasher.HashEquals(row.PreviousTokenHash, presentedHash))
            {
                row.RevokedAt = issuedAt;
                Save();
                return DeviceTokenRotateStatus.ReplayRevoked;
            }

            if (!DeviceTokenHasher.HashEquals(row.TokenHash, presentedHash))
                return DeviceTokenRotateStatus.Invalid;

            row.PreviousTokenHash = row.TokenHash;
            row.TokenHash = newHash;
            row.IssuedAt = issuedAt;
            row.ExpiresAt = expiresAt;
            expiresAtUtc = expiresAt;
            Save();
            return DeviceTokenRotateStatus.Ok;
        }
    }

    public bool RevokeDeviceToken(string account, string deviceId, DateTimeOffset now)
    {
        using (EnterStore())
        {
            var key = DeviceKey(account, deviceId);
            if (!_deviceTokens.TryGetValue(key, out MemoryDeviceTokenRow? row) || row.RevokedAt != null)
                return false;
            row.RevokedAt = now;
            Save();
            return true;
        }
    }

    public int RevokeAllDeviceTokens(string account, DateTimeOffset now)
    {
        string loginAccount = AccountLoginNames.Require(account);
        int count = 0;
        using (EnterStore())
        {
            foreach (MemoryDeviceTokenRow row in _deviceTokens.Values)
            {
                if (!AccountLoginNames.EqualsNormalized(row.Account, loginAccount) || row.RevokedAt != null)
                    continue;
                row.RevokedAt = now;
                count++;
            }

            if (count > 0)
                Save();
            return count;
        }
    }

    public DeviceTokenValidateStatus TryValidateWebDeviceToken(
        string deviceId,
        byte[] presentedHash,
        DateTimeOffset now,
        out string account)
    {
        account = "";
        using (EnterStore())
        {
            foreach (MemoryDeviceTokenRow row in _deviceTokens.Values)
            {
                if (row.DeviceId != deviceId)
                    continue;
                if (row.Scope != DeviceTokenScope.Web)
                    continue;
                if (row.RevokedAt != null || now >= row.ExpiresAt)
                    continue;
                if (!DeviceTokenHasher.HashEquals(row.TokenHash, presentedHash))
                    continue;
                account = row.Account;
                return DeviceTokenValidateStatus.Valid;
            }

            return DeviceTokenValidateStatus.Invalid;
        }
    }
}