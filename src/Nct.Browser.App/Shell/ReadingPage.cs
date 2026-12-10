namespace Nct.Browser.App.Shell;

/// <summary>Native read-later list with unread/read sections.</summary>
internal sealed class ReadingPage : ContentPage
{
    private readonly ReadingStore store;
    private readonly Func<Uri, Task> open;
    private readonly VerticalStackLayout rows = new() { Spacing = 8 };
    private readonly Label status = new();

    public ReadingPage(ReadingStore store, Func<Uri, Task> open)
    {
        this.store = store;
        this.open = open;
        Title = "Reading list";
        var close = new Button { Text = "Close" };
        close.Clicked += async (_, _) => await Navigation.PopModalAsync();
        Content = new Grid
        {
            Padding = 20,
            RowDefinitions = new RowDefinitionCollection { new() { Height = GridLength.Auto }, new() { Height = GridLength.Star }, new() { Height = GridLength.Auto } },
            Children = { new HorizontalStackLayout { Spacing = 12, Children = { new Label { Text = "Reading list", FontSize = 24 }, close } }, new ScrollView { Content = rows }, status }
        };
        var grid = (Grid)Content;
        grid.SetRow(grid.Children[1], 1);
        Grid.SetRow(status, 2);
        Render();
    }

    protected override void OnAppearing() { base.OnAppearing(); Render(); }

    private void Render()
    {
        rows.Children.Clear();
        IReadOnlyList<ReadingItem> items;
        try { items = store.Read(); }
        catch (Exception ex) { status.Text = $"Reading list unavailable: {ex.Message}"; return; }
        if (items.Count == 0) { rows.Children.Add(new Label { Text = "Nothing saved yet. Open a page and choose Reading list → Save this page." }); return; }
        foreach (var section in new[] { ("Unread", items.Where(item => !item.Read)), ("Finished", items.Where(item => item.Read)) })
        {
            var sectionItems = section.Item2.ToArray();
            if (sectionItems.Length == 0) continue;
            rows.Children.Add(new Label { Text = section.Item1, FontSize = 16, FontAttributes = FontAttributes.Bold });
            foreach (var entry in sectionItems)
            {
                var item = entry;
                var line = new Label { Text = $"{item.Title}   {item.Url}" };
                var openButton = new Button { Text = "Open", Padding = new Thickness(8, 2) };
                openButton.Clicked += async (_, _) =>
                {
                    if (Uri.TryCreate(item.Url, UriKind.Absolute, out var uri)) await open(uri);
                };
                var toggle = new Button { Text = item.Read ? "Mark unread" : "Mark read", Padding = new Thickness(8, 2) };
                toggle.Clicked += (_, _) =>
                {
                    try { store.MarkRead(item.Id, !item.Read); Render(); }
                    catch (Exception ex) { status.Text = ex.Message; }
                };
                var remove = new Button { Text = "Remove", Padding = new Thickness(8, 2) };
                remove.Clicked += (_, _) =>
                {
                    try { store.Remove(item.Id); Render(); }
                    catch (Exception ex) { status.Text = ex.Message; }
                };
                rows.Children.Add(new HorizontalStackLayout { Spacing = 8, Children = { line, openButton, toggle, remove } });
            }
        }
    }
}
