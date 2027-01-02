using Fineage.Accounts;
using Fineage.Game.AntiBot;
using Fineage.Game.Punishment;
using Fineage.Game.Verification;
using Fineage.Protocol;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    const int AdminHttpIngressObjectId = -9001;
    ZoneSession? _adminHttpIngressSession;

    ZoneSession AdminHttpIngressSession()
    {
        if (_adminHttpIngressSession != null)
            return _adminHttpIngressSession;
        var session = new ZoneSession();
        session.Bind(AdminHttpIngressObjectId, "__antibot_admin_http__", "AntibotAdmin", classId: 0);
        _adminHttpIngressSession = session;
        return session;
    }

    public Task<IReadOnlyList<AntiBotFlaggedRow>> QueryAntiBotFlaggedAsync(
        int minScore,
        int limit,
        string? search,
        CancellationToken ct) =>
        AdminHttpAsync(
            "antibot-flagged",
            () => BuildAntiBotFlaggedRows(minScore, limit, search),
            ct);

    public Task<bool> SetAccountEconomyFrozenAsync(string account, bool frozen, CancellationToken ct) =>
        AdminHttpAsync(
            "antibot-freeze",
            () => SetAccountEconomyFrozenOnSimulation(account, frozen),
            ct);

    public Task<bool> ChallengeAccountReverifyAsync(string account, CancellationToken ct) =>
        AdminHttpAsync(
            "antibot-challenge",
            () => ChallengeAccountReverifyOnSimulation(account),
            ct);

    public Task<IReadOnlyList<string>> BanCascadeLinkedAccountsAsync(string account, CancellationToken ct) =>
        AdminHttpAsync(
            "antibot-ban-cascade",
            () => BanCascadeLinkedAccountsOnSimulation(account),
            ct);

    Task<T> AdminHttpAsync<T>(string what, Func<T> body, CancellationToken ct) =>
        OnSimulationAsync(AdminHttpIngressSession(), what, body, ct);

    IReadOnlyList<AntiBotFlaggedRow> BuildAntiBotFlaggedRows(int minScore, int limit, string? search)
    {
        int clampedMin = Math.Clamp(minScore, 0, 100);
        int clampedLimit = Math.Clamp(limit, 1, 500);
        IReadOnlyList<BotSuspicionSnapshot> snapshots = GetBotSuspicionFlaggedSnapshots(clampedMin, clampedLimit);
        string? needle = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        var rows = new List<AntiBotFlaggedRow>(snapshots.Count);
        long now = NowUnixMs();
        foreach (BotSuspicionSnapshot snap in snapshots)
        {
            CharacterRecord? character = _accounts?.FindByCharacterId(snap.CharacterObjectId)
                ?? _accounts?.FindById(snap.Account, snap.CharacterObjectId);
            string name = character?.Name ?? $"#{snap.CharacterObjectId}";
            if (needle != null
                && !snap.Account.Contains(needle, StringComparison.OrdinalIgnoreCase)
                && !name.Contains(needle, StringComparison.OrdinalIgnoreCase))
                continue;
            AccountVerificationSnapshot verification = _accounts == null
                ? AccountVerificationSnapshot.Unverified
                : _accounts.GetAccountVerificationState(snap.Account).Verification;
            BotSuspicionSessionStats sessionStats = _botSuspicion?.TryGetSessionStats(
                snap.CharacterObjectId,
                now,
                out BotSuspicionSessionStats stats) == true
                ? stats
                : new BotSuspicionSessionStats(0, 0, 0, 0);
            rows.Add(new AntiBotFlaggedRow(
                snap.Account,
                snap.CharacterObjectId,
                name,
                snap.Score,
                snap.Reasons,
                snap.ScoredAtUnixMs,
                AntiBotAdminModels.ToStatus(verification),
                AntiBotAdminModels.ToSessionStats(sessionStats)));
        }

        return rows;
    }

    bool SetAccountEconomyFrozenOnSimulation(string account, bool frozen)
    {
        if (_accounts == null || !AccountLoginNames.TryNormalizeWire(account, out string login))
        {
            ZoneLog.Warn($"antibot economy freeze refused: store unavailable or bad account '{account}'");
            return false;
        }

        if (!_accounts.TrySetAccountEconomyFrozen(login, frozen))
        {
            ZoneLog.Warn($"antibot economy freeze failed account={login} frozen={frozen}");
            return false;
        }

        ZoneLog.Info($"antibot economy frozen={frozen} account={login}");
        return true;
    }

    bool ChallengeAccountReverifyOnSimulation(string account)
    {
        if (_accounts == null || !AccountLoginNames.TryNormalizeWire(account, out string login))
            return false;
        if (!_accounts.TrySetAccountReverifyRequired(login, true))
            return false;
        var notice = ToSystemMessage(VerificationRequiredNotice());
        foreach (var player in Players())
        {
            if (player.Session == null
                || !string.Equals(player.Session.Account, login, StringComparison.OrdinalIgnoreCase))
                continue;
            var localized = Localize(player.Session, notice);
            NetBridge?.FanoutSystemMessage(
                [player.ObjectId],
                new SystemMessageMsg
                {
                    Id = localized.Id,
                    Text = localized.Text,
                    Key = localized.Key,
                    Params = localized.Params ?? [],
                });
        }

        ZoneLog.Info($"antibot reverify challenge account={login}");
        return true;
    }

    static VerificationNotice VerificationRequiredNotice() =>
        new("account.verification.required", "Verify your account to continue playing.");

    IReadOnlyList<string> BanCascadeLinkedAccountsOnSimulation(string account)
    {
        if (_accounts == null || !AccountLoginNames.TryNormalizeWire(account, out string seed))
            return [];
        IReadOnlyList<string> linked = _accounts.ListAccountsLinkedByVerification(seed);
        long now = NowUnixMs();
        var banned = new List<string>(linked.Count);
        foreach (string target in linked)
        {
            if (!_accounts.AccountExists(target))
                continue;
            string? error = _punishments.StartPunishment(
                target,
                PunishmentAffect.Account,
                PunishmentType.Ban,
                0,
                "Antibot cascade ban",
                punishedBy: "antibot-admin-http",
                gmObjectId: 0,
                now);
            if (error == null || error == "already_active")
                banned.Add(target);
        }

        foreach (var player in Players())
        {
            if (player.Session?.Account is not { } liveAccount)
                continue;
            if (banned.Any(a => string.Equals(a, liveAccount, StringComparison.OrdinalIgnoreCase)))
                KickBannedOnline(player.ObjectId);
        }

        ZoneLog.Info($"antibot ban cascade seed={seed} banned={string.Join(',', banned)}");
        return banned;
    }
}