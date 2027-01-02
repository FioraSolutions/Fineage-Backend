using Fineage.Accounts;
using Fineage.Game.L10n;
using Fineage.Protocol;
using Fineage.Zone.NpcHtml;
using Fineage.Zone.Spawns;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    static LocalizationCatalog LoadLocalization()
    {
        var log = new FineageLocalizationLog();
        string? directory = GameDataPaths.FindDataDirectory(AppContext.BaseDirectory)
            ?? GameDataPaths.FindDataDirectory(Directory.GetCurrentDirectory());
        return directory == null ? LocalizationCatalog.Empty(log) : LocalizationCatalog.Load(directory, log);
    }

    /// <summary>The NPC page for this player's language. Missing pages log through the catalog.</summary>
    public string ReadNpcPage(string? locale, string? npcType, int npcId, int page) =>
        _pages.ReadNpc(locale, npcType, npcId, page);

    /// <summary>
    /// Loads a page under <c>data/html</c> and sends it through the single NPC sender, naming the file so a token the
    /// sender cannot fill is logged with it. False when neither locale has the page (the miss is logged by the reader).
    /// </summary>
    bool TrySendPage(ZoneSession session, ZoneEntity player, ZoneEntity npc, string relative)
    {
        if (!TryPage(session.Language, relative, out string html))
            return false;
        SendHtml(session, player, npc, html, relative);
        return true;
    }

    internal bool TryPage(string? locale, string relative, out string html)
    {
        string? page = _pages.File(locale, relative);
        if (page == null)
        {
            html = "";
            return false;
        }

        html = page;
        return true;
    }

    /// <summary>Fills <see cref="SystemMessageMsg.Text"/> from <see cref="SystemMessageMsg.Key"/> for this player.</summary>
    public SystemMessageMsg Localize(ZoneSession session, SystemMessageMsg message)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(message);
        if (string.IsNullOrEmpty(message.Key))
            return message;
        message.Text = _l10n.Format(message.Key, session.Language, message.Text, Args(message.Params));
        return message;
    }

    SystemMessageMsg Localize(ZoneEntity player, SystemMessageMsg message) =>
        Localize(player.Session ?? new ZoneSession(), message);

    static object?[] Args(string[]? parms)
    {
        if (parms == null || parms.Length == 0)
            return [];
        var args = new object?[parms.Length];
        for (int i = 0; i < parms.Length; i++)
            args[i] = parms[i];
        return args;
    }

    /// <summary>
    /// Applies the EnterWorld language tail. A sent tag is stored on the account and copied onto the
    /// session. An omitted tail (older clients) uses the language stored at login, which defaults to English.
    /// </summary>
    public void ApplyPlayerLanguage(ZoneSession session, string? sent)
    {
        ArgumentNullException.ThrowIfNull(session);
        string language;
        if (sent != null)
        {
            language = PlayerLocale.Normalize(sent);
            _accounts?.TrySetLanguage(session.Account, language);
        }
        else
        {
            language = _accounts?.GetLanguage(session.Account) ?? PlayerLocale.Default;
        }

        session.SetLanguage(language);
    }

    public Task<string?> TryLanguageVoicedAsync(ZoneSession session, string? localeArg, CancellationToken ct) =>
        Task.FromResult(TryLanguageVoiced(session, localeArg));

    /// <summary>Voiced <c>.lang en</c> / <c>.lang ru</c>: updates session and account language.</summary>
    string? TryLanguageVoiced(ZoneSession session, string? localeArg)
    {
        if (!IsLive(session))
            return "world";
        if (string.IsNullOrWhiteSpace(localeArg))
        {
            SelfLocalizedLine(session, new SystemMessageMsg
            {
                Id = ChatProtocol.SystemPlain,
                Key = "language.usage",
                Text = "Usage: .lang en | .lang ru",
                Params = []
            });
            return null;
        }

        string raw = localeArg.Trim();
        if (!PlayerLocale.TryNormalize(raw, out string language))
        {
            language = PlayerLocale.Default;
            ZoneLog.Warn($"[language] account={session.Account} obj={session.ObjectId} ignored invalid tag '{raw}'; using {language}");
        }

        _accounts?.TrySetLanguage(session.Account, language);
        session.SetLanguage(language);
        SelfLocalizedLine(session, new SystemMessageMsg
        {
            Id = ChatProtocol.SystemPlain,
            Key = "language.set",
            Text = "Player language set to {0}.",
            Params = [language]
        });
        ZoneLog.Info($"[language] account={session.Account} obj={session.ObjectId} set locale={language}");
        return null;
    }
}
