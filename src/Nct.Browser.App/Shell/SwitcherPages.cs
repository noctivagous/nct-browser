namespace Nct.Browser.App.Shell;

/// <summary>Fuzzy tab search over titles and URLs.</summary>
internal sealed class TabSwitcherPage : ContentPage
{
    private readonly IReadOnlyList<BrowserTab> tabs;
    private readonly Func<BrowserTab, Task> choose;
    private readonly Entry filter = new() { Placeholder = "Search tabs" };
    private readonly VerticalStackLayout rows = new() { Spacing = 4 };

    public TabSwitcherPage(IReadOnlyList<BrowserTab> tabs, Func<BrowserTab, Task> choose)
    {
        this.tabs = tabs;
        this.choose = choose;
        Title = "Search tabs";
        filter.TextChanged += (_, _) => Render();
        filter.Completed += (_, _) => _ = ChooseBestAsync();
        var close = new Button { Text = "Close" };
        close.Clicked += async (_, _) => await Navigation.PopModalAsync();
        Content = new VerticalStackLayout
        {
            Padding = 20, Spacing = 10,
            Children = { new HorizontalStackLayout { Spacing = 12, Children = { new Label { Text = "Search tabs", FontSize = 24 }, close } }, filter, new ScrollView { Content = rows } }
        };
        Render();
    }

    private static string TitleOf(BrowserTab tab) =>
        tab.View.CurrentUri is { } uri ? $"{uri.Host}{uri.PathAndQuery}" : "New tab";

    private IReadOnlyList<BrowserTab> Matches()
    {
        var query = filter.Text?.Trim() ?? "";
        if (query.Length == 0) return tabs;
        return tabs.Select(tab => (Tab: tab, Score: new[] { TabManager.FuzzyScore(TitleOf(tab), query), TabManager.FuzzyScore(tab.View.CurrentUri?.ToString() ?? "", query) }.Max()))
            .Where(match => match.Score is not null)
            .OrderByDescending(match => match.Score)
            .Select(match => match.Tab).ToArray();
    }

    private void Render()
    {
        rows.Children.Clear();
        var matches = Matches();
        if (matches.Count == 0) { rows.Children.Add(new Label { Text = "No matching tabs." }); return; }
        foreach (var tab in matches)
        {
            var button = new Button { Text = (tab.IsPinned ? "📌 " : "") + TitleOf(tab), HorizontalOptions = LayoutOptions.Fill };
            button.Clicked += async (_, _) => { await Navigation.PopModalAsync(); await choose(tab); };
            rows.Children.Add(button);
        }
    }

    private async Task ChooseBestAsync()
    {
        var best = Matches().FirstOrDefault();
        if (best is null) return;
        await Navigation.PopModalAsync();
        await choose(best);
    }
}

/// <summary>Command palette: a binding surface over the command registry.</summary>
internal sealed class CommandPalettePage : ContentPage
{
    private readonly CommandRegistry registry;
    private readonly Entry filter = new() { Placeholder = "Type a command" };
    private readonly VerticalStackLayout rows = new() { Spacing = 4 };
    private readonly Label status = new();

    public CommandPalettePage(CommandRegistry registry)
    {
        this.registry = registry;
        Title = "Command palette";
        filter.TextChanged += (_, _) => Render();
        filter.Completed += (_, _) => _ = RunBestAsync();
        var close = new Button { Text = "Close" };
        close.Clicked += async (_, _) => await Navigation.PopModalAsync();
        Content = new VerticalStackLayout
        {
            Padding = 20, Spacing = 10,
            Children = { new HorizontalStackLayout { Spacing = 12, Children = { new Label { Text = "Commands", FontSize = 24 }, close } }, filter, new ScrollView { Content = rows }, status }
        };
        Render();
    }

    private IReadOnlyList<CommandInfo> Matches()
    {
        var runnable = registry.List().Where(info => !info.RequiresArgument).ToArray();
        var query = filter.Text?.Trim() ?? "";
        if (query.Length == 0) return runnable;
        return runnable.Select(info => (Info: info, Score: TabManager.FuzzyScore($"{info.Name} {info.Description}", query)))
            .Where(match => match.Score is not null)
            .OrderByDescending(match => match.Score)
            .Select(match => match.Info).ToArray();
    }

    private void Render()
    {
        rows.Children.Clear();
        var matches = Matches();
        if (matches.Count == 0) { rows.Children.Add(new Label { Text = "No matching commands." }); return; }
        foreach (var info in matches)
        {
            var button = new Button { Text = string.IsNullOrEmpty(info.Description) ? info.Name : $"{info.Name} — {info.Description}", HorizontalOptions = LayoutOptions.Fill };
            button.Clicked += async (_, _) =>
            {
                try { await Navigation.PopModalAsync(); await registry.ExecuteAsync(info.Name); }
                catch (Exception ex) { status.Text = ex.Message; }
            };
            rows.Children.Add(button);
        }
    }

    private async Task RunBestAsync()
    {
        var best = Matches().FirstOrDefault();
        if (best is null) return;
        try { await Navigation.PopModalAsync(); await registry.ExecuteAsync(best.Name); }
        catch (Exception ex) { status.Text = ex.Message; }
    }
}
