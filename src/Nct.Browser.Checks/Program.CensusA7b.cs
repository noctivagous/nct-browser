using System.Text;
using Nct.Browser.App.Shell;
using Nct.Browser.Core;
using Nct.Browser.Core.Network;
using Nct.Layout.Browser;

internal partial class Program
{
    // ---- 358. Shell omnibox engine (A7b chrome service) ----
    internal static async Task Section358()
    {
        var shellTestDirectory = Path.Combine(Path.GetTempPath(), "nct-omnibox-check-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(shellTestDirectory);
        try
        {
            var history = new HistoryStore(new ProfileStore(Path.Combine(shellTestDirectory, "history-profile")));
            var before = DateTimeOffset.UtcNow.AddSeconds(-1);
            await history.RecordAsync(new HistoryVisit("https://intranet/", "Intranet", before));
            var settings = new SettingsStore(new ProfileStore(Path.Combine(shellTestDirectory, "profile")));
            settings.Write(new BrowserSettings("https://search.example/?q={query}"));
            var omnibox = new Omnibox(settings.Read(), history.HasHostAsync);
            var searchDecision = await omnibox.ClassifyAsync("hello world");
            Check(searchDecision.Action == OmniboxAction.Search && searchDecision.Target?.Query == "?q=hello%20world", "omnibox searches spaced input with the configured search engine");
            Check((await omnibox.ClassifyAsync("example.com/path")).Action == OmniboxAction.Navigate, "omnibox navigates known IANA TLD hosts");
            Check((await omnibox.ClassifyAsync("localhost:5173")).Target?.Port == 5173, "omnibox navigates localhost with a port");
            Check((await omnibox.ClassifyAsync("127.0.0.1:8000")).Target?.Port == 8000, "omnibox navigates IP addresses");
            var historyDecision = await omnibox.ClassifyAsync("intranet");
            Check(historyDecision.Action == OmniboxAction.Navigate && historyDecision.SuggestSearch, "omnibox recognizes an exact single-word history host");
            Check((await omnibox.ClassifyAsync("unseenword")).Action == OmniboxAction.Search, "omnibox searches an unknown single word");
            Check((await omnibox.ClassifyAsync("site: example.com")).Action == OmniboxAction.Search, "omnibox treats reserved prefixes as searches");
            Check((await omnibox.ClassifyAsync("https://example.test/")).Action == OmniboxAction.Navigate, "omnibox navigates explicit schemes");
            Check(Omnibox.ParsePrefix("bm: pasta") is { Scope: OmniboxScope.Bookmarks, Query: "pasta" }, "omnibox parses the bookmarks prefix");
            Check(Omnibox.ParsePrefix("SITE:example.test cake") is { Scope: OmniboxScope.Site, Host: "example.test", Query: "cake" }, "omnibox parses the site prefix case-insensitively");
            Check(Omnibox.ParsePrefix("site:") is { Scope: OmniboxScope.Site, Host: null }, "omnibox accepts a bare site prefix");
            Check(Omnibox.ParsePrefix("plain input") is { Scope: OmniboxScope.Web, Query: "plain input" }, "omnibox leaves unprefixed input alone");
            Check(Omnibox.SplitDisplayDomain("https://www.example.com:8080/a?b=c") is { Prefix: "https://www.", Domain: "example.com", Suffix: ":8080/a?b=c" },
                "omnibox display dims subdomains and paths around the registrable domain");
            Check(Omnibox.SplitDisplayDomain("https://www.example.co.uk/") is { Prefix: "https://www.", Domain: "example.co.uk", Suffix: "/" },
                "omnibox display treats short middle labels as second-level suffixes");
            Check(Omnibox.SplitDisplayDomain("http://localhost:5173/app") is { Prefix: "http://", Domain: "localhost", Suffix: ":5173/app" },
                "omnibox display keeps single-label hosts whole");
            Check(Omnibox.SplitDisplayDomain("not a url") is { Prefix: "", Domain: "not a url", Suffix: "" },
                "omnibox display renders non-URLs whole");
            var bookmarkDecision = await omnibox.ClassifyAsync("bm: second");
            Check(bookmarkDecision is { Action: OmniboxAction.Search, Scope: OmniboxScope.Bookmarks } && bookmarkDecision.Target?.Query.Contains("second") == true,
                "omnibox searches the remainder for the bookmarks prefix");
            var siteDecision = await omnibox.ClassifyAsync("site:example.test second");
            Check(siteDecision is { Action: OmniboxAction.Search, Scope: OmniboxScope.Site, ScopeHost: "example.test" } && siteDecision.Target?.Query.Contains("example.test") == true,
                "omnibox keeps the site scope in the search destination");
            var configured = new BrowserSettings("https://other.example/?q={query}", "new-tab", "dark", shellTestDirectory);
            settings.Write(configured);
            omnibox.UpdateSettings(configured);
            Check((await omnibox.ClassifyAsync("search text")).Target?.Host == "other.example", "changing settings updates the search destination");
        }
        finally { Directory.Delete(shellTestDirectory, true); }
        Console.WriteLine("A7b omnibox checks passed");
    }

    // ---- 359. Shell settings catalog (A7b chrome service; the overlay UI stays App-only) ----
    internal static void Section359()
    {
        Check(SettingsCatalog.Sections.Count == 10 && SettingsCatalog.Sections.All(section => section.Id.Length > 0 && section.Title.Length > 0),
            "settings catalog lists ten top-level sections");
        Check(SettingsCatalog.Sections.Count(section => section.IsPlaceholder) == 2 &&
            SettingsCatalog.Find("ai") is { IsPlaceholder: true } &&
            SettingsCatalog.Find("bimodal") is { IsPlaceholder: true, Children: [{ Id: "keypilot" }, { Id: "overlaygrid" }] } &&
            SettingsCatalog.Find("file-rendering") is { IsPlaceholder: false } &&
            SettingsCatalog.Find("fingerprint") is { IsPlaceholder: true } &&
            SettingsCatalog.Find("location") is { IsPlaceholder: true } &&
            SettingsCatalog.Find("pinned") is { IsPlaceholder: true } &&
            SettingsCatalog.Find("recent-access") is { IsPlaceholder: true } &&
            SettingsCatalog.Find("runners") is { IsPlaceholder: false } &&
            SettingsCatalog.Find("python") is { IsPlaceholder: true } &&
            SettingsCatalog.Find("lua") is { IsPlaceholder: true },
            "placeholder sections are present and marked, live sections are not");
        Console.WriteLine("A7b settings-catalog checks passed");
    }

    // ---- 360. Shell secondary-layer registry (A7b chrome service; the MAUI host stays App-only) ----
    internal static void Section360()
    {
        var layer = new SecondaryLayerRegistry();
        layer.Register("Settings", SecondaryBoundsMode.ViewportBound, () => new object());
        layer.Register("Bookmarks", SecondaryBoundsMode.PageOverlay, () => new object());
        layer.Register("Inline", SecondaryBoundsMode.PageIntegrated, () => new object());
        Check(layer.Get("Settings").Mode == SecondaryBoundsMode.ViewportBound &&
            layer.Get("Bookmarks").Mode == SecondaryBoundsMode.PageOverlay &&
            layer.Get("Inline").Mode == SecondaryBoundsMode.PageIntegrated &&
            layer.List().Count == 3,
            "secondary layer elements register with their bounds mode");
        Console.WriteLine("A7b secondary-layer checks passed");
    }

    // ---- 361. Shell page saver (A7b chrome service) ----
    internal static void Section361()
    {
        Check(PageSaver.FileNameFor(new Uri("https://example.test/docs/a?x=1"), ".html") == "example.test-docs-a.html", "saved pages are named by host and path");
        Check(PageSaver.FileNameFor(new Uri("https://example.test/"), ".pdf").EndsWith(".pdf"), "saved PDFs keep their extension");
        Check(PageSaver.BuildText([("a", "  Hello  "), ("b", "  "), ("c", "world")]) == "Hello\nworld", "saved text collapses whitespace and skips blank nodes");
        Console.WriteLine("A7b page-saver checks passed");
    }
}
