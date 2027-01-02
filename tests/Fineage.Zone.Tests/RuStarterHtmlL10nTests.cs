using Fineage.Game.L10n;
using Fineage.Game.Services;
using Fineage.Zone.NpcHtml;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Shipped Russian HTML under <c>data/l10n/ru/html</c> must keep wire tokens identical to English.
/// </summary>
public sealed class RuStarterHtmlL10nTests
{
    static string DataRoot()
    {
        string? mapFile = TeleportCatalog.FindFile(MapRegionCatalog.FileName)
            ?? throw new InvalidOperationException("map-regions.json not found");
        return Path.GetDirectoryName(mapFile)
            ?? throw new InvalidOperationException("map-regions.json has no directory");
    }

    [Fact]
    public void Every_shipped_Russian_html_page_matches_English_bypass_and_placeholders()
    {
        string ruHtmlRoot = Path.Combine(DataRoot(), "l10n", "ru", "html");
        if (!Directory.Exists(ruHtmlRoot))
            return;

        var log = new ListLocalizationLog();
        var l10n = LocalizationCatalog.Load(DataRoot(), log);
        var english = NpcHtmlCatalog.LoadDefault();
        var pages = new LocalizedHtml(l10n, english);
        var failures = new List<string>();

        foreach (string path in Directory.EnumerateFiles(ruHtmlRoot, "*.htm", SearchOption.AllDirectories)
                     .Concat(Directory.EnumerateFiles(ruHtmlRoot, "*.html", SearchOption.AllDirectories)))
        {
            string relative = Path.GetRelativePath(ruHtmlRoot, path).Replace('\\', '/');
            string key = "html/" + relative;
            if (!l10n.TryExact("ru", key, out string russian))
                continue;

            string? englishBody = TryReadEnglishSource(DataRoot(), pages, relative);
            if (englishBody == null)
            {
                failures.Add($"{relative}: no English source");
                continue;
            }

            if (!HtmlL10nMarkup.BypassActions(englishBody).SequenceEqual(HtmlL10nMarkup.BypassActions(russian)))
                failures.Add($"{relative}: bypass actions differ");
            if (!HtmlL10nMarkup.PlaceholderTokens(englishBody).SequenceEqual(HtmlL10nMarkup.PlaceholderTokens(russian)))
                failures.Add($"{relative}: placeholders differ");
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    static string? TryReadEnglishSource(string dataRoot, LocalizedHtml pages, string relative)
    {
        if (relative.StartsWith("quests/", StringComparison.OrdinalIgnoreCase))
        {
            string path = Path.Combine(dataRoot, relative.Replace('/', Path.DirectorySeparatorChar));
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }

        return pages.File("en", relative);
    }
}