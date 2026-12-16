namespace Nct.Browser.App.Shell;

/// <summary>Native, searchable history grouped by day, site, or browsing session.</summary>
internal sealed class HistoryPage : ContentPage
{
    private readonly HistoryStore store;
    private readonly Func<Uri, Task> open;
    private readonly Entry search = new() { Placeholder = "Search history" };
    private readonly Picker grouping = new() { ItemsSource = new[] { "By day", "By site", "By session" }, SelectedIndex = 0 };
    private readonly VerticalStackLayout rows = new() { Spacing = 8 };
    private readonly Label status = new();
    private int serial;

    public HistoryPage(HistoryStore store, Func<Uri, Task> open)
    {
        this.store = store;
        this.open = open;
        Title = "History";
        search.TextChanged += (_, _) => _ = ReloadAsync();
        grouping.SelectedIndexChanged += (_, _) => _ = ReloadAsync();
        var clear = new Button { Text = "Clear all history" };
        clear.Clicked += OnClearAsync;
        var close = new Button { Text = "Close" };
        close.Clicked += async (_, _) => await Navigation.PopModalAsync();
        Content = new Grid
        {
            Padding = 20,
            RowDefinitions = new RowDefinitionCollection { new() { Height = GridLength.Auto }, new() { Height = GridLength.Auto }, new() { Height = GridLength.Star }, new() { Height = GridLength.Auto } },
            Children =
            {
                new HorizontalStackLayout { Spacing = 12, Children = { new Label { Text = "History", FontSize = 24 }, close } },
                new HorizontalStackLayout { Spacing = 12, Children = { search, grouping, clear } },
                new ScrollView { Content = rows }, status
            }
        };
        var grid = (Grid)Content;
        grid.SetRow(grid.Children[1], 1);
        grid.SetRow(grid.Children[2], 2);
        Grid.SetRow(status, 3);
        _ = ReloadAsync();
    }

    private async Task ReloadAsync()
    {
        var stamp = ++serial;
        try
        {
            await Task.Delay(150);
            if (stamp != serial) return;
            var entries = await store.ListAsync(search.Text, 500);
            if (stamp != serial) return;
            var groups = HistoryStore.GroupEntries(entries, (HistoryStore.HistoryGrouping)grouping.SelectedIndex);
            rows.Children.Clear();
            if (groups.Count == 0) { rows.Children.Add(new Label { Text = "No history matches." }); return; }
            foreach (var group in groups)
            {
                rows.Children.Add(new Label { Text = group.Title, FontSize = 16, FontAttributes = FontAttributes.Bold });
                foreach (var entry in group.Entries)
                {
                    var line = new Label { Text = $"{entry.Title}   {entry.Url}\n{entry.VisitedAt.ToLocalTime():g}", FontSize = 12 };
                    var visit = entry;
                    var openButton = new Button { Text = "Open", Padding = new Thickness(8, 2) };
                    openButton.Clicked += async (_, _) =>
                    {
                        if (Uri.TryCreate(visit.Url, UriKind.Absolute, out var uri)) await open(uri);
                    };
                    var delete = new Button { Text = "Delete", Padding = new Thickness(8, 2) };
                    delete.Clicked += async (_, _) =>
                    {
                        try { await store.DeleteVisitAsync(visit.Id); await ReloadAsync(); }
                        catch (Exception ex) { status.Text = ex.Message; }
                    };
                    rows.Children.Add(new HorizontalStackLayout
                    {
                        Spacing = 8,
                        Children = { new VerticalStackLayout { Children = { line }, VerticalOptions = LayoutOptions.Center }, openButton, delete }
                    });
                }
            }
        }
        catch (Exception ex) { status.Text = $"History unavailable: {ex.Message}"; }
    }

    private async void OnClearAsync(object? sender, EventArgs e)
    {
        if (!await DisplayAlertAsync("Clear history", "Delete all browsing history? Omnibox recent entries are kept.", "Clear", "Cancel")) return;
        try { await store.ClearAsync(); await ReloadAsync(); status.Text = "History cleared."; }
        catch (Exception ex) { status.Text = $"History could not be cleared: {ex.Message}"; }
    }
}
