namespace Nct.Browser.App.Shell;

/// <summary>Native bookmark browsing and management surface.</summary>
internal sealed class BookmarkManagerPage : ContentPage
{
    private readonly BookmarkStore store;
    private readonly Func<BookmarkItem, Task> open;
    private readonly Action changed;
    private readonly VerticalStackLayout rows = new() { Spacing = 4 };
    private readonly Label status = new();
    private readonly Label location = new();
    private readonly Entry search = new() { Placeholder = "Search bookmarks" };
    private Guid? folder;

    public BookmarkManagerPage(BookmarkStore store, Func<BookmarkItem, Task> open, Action changed)
    {
        this.store = store;
        this.open = open;
        this.changed = changed;
        Title = "Bookmarks";
        var back = new Button { Text = "Up" };
        back.Clicked += (_, _) => { var current = store.Read().FirstOrDefault(item => item.Id == folder); folder = current?.ParentId; Render(); };
        var newFolder = new Button { Text = "New folder" };
        newFolder.Clicked += async (_, _) => await CreateFolderAsync();
        var import = new Button { Text = "Import HTML" };
        import.Clicked += async (_, _) => await ImportAsync();
        var export = new Button { Text = "Export HTML" };
        export.Clicked += async (_, _) => await ExportAsync();
        var close = new Button { Text = "Close" };
        close.Clicked += async (_, _) => await Navigation.PopModalAsync();
        search.TextChanged += (_, _) => Render();
        Content = new Grid
        {
            Padding = 20,
            RowDefinitions = new RowDefinitionCollection
            {
                new() { Height = GridLength.Auto }, new() { Height = GridLength.Auto },
                new() { Height = GridLength.Auto }, new() { Height = GridLength.Star }, new() { Height = GridLength.Auto }
            },
            Children =
            {
                new HorizontalStackLayout { Spacing = 6, Children = { back, newFolder, import, export, close } },
                search, location, new ScrollView { Content = rows }, status
            }
        };
        var grid = (Grid)Content;
        Grid.SetRow(search, 1);
        Grid.SetRow(location, 2);
        grid.SetRow(grid.Children[3], 3);
        Grid.SetRow(status, 4);
        Render();
    }

    private void Render()
    {
        try
        {
            var items = store.Read();
            var current = items.FirstOrDefault(item => item.Id == folder);
            if (folder is not null && (current is null || current.Url is not null)) folder = null;
            var query = search.Text?.Trim() ?? "";
            location.Text = query.Length == 0 ? current?.Title ?? "Bookmarks bar" : "Search results";
            rows.Children.Clear();
            var visible = query.Length == 0 ? items.Where(item => item.ParentId == folder) : items.Where(item =>
                item.Title.Contains(query, StringComparison.OrdinalIgnoreCase) || (item.Url?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false));
            foreach (var item in visible)
            {
                var row = new Grid { ColumnDefinitions = new ColumnDefinitionCollection
                    { new() { Width = GridLength.Star }, new() { Width = GridLength.Auto }, new() { Width = GridLength.Auto } }, ColumnSpacing = 6 };
                var label = new Button { Text = item.Url is null ? $"📁 {item.Title}" : $"{item.Title}   {item.Url}", HorizontalOptions = LayoutOptions.Fill };
                label.Clicked += async (_, _) =>
                {
                    if (item.Url is null) { folder = item.Id; search.Text = ""; Render(); }
                    else { await Navigation.PopModalAsync(); await open(item); }
                };
                var edit = new Button { Text = "Edit" };
                edit.Clicked += async (_, _) => await EditAsync(item);
                var remove = new Button { Text = "Delete" };
                remove.Clicked += async (_, _) => await DeleteAsync(item);
                row.Add(label, 0);
                row.Add(edit, 1);
                row.Add(remove, 2);
                rows.Children.Add(row);
            }
        }
        catch (Exception ex) { status.Text = $"Bookmarks unavailable: {ex.Message}"; }
    }

    private async Task CreateFolderAsync()
    {
        var title = await DisplayPromptAsync("New folder", "Folder name");
        if (title is null) return;
        try { store.Add(folder, title, null); changed(); Render(); }
        catch (Exception ex) { status.Text = ex.Message; }
    }

    private async Task EditAsync(BookmarkItem item)
    {
        if (item.Url is null)
        {
            var title = await DisplayPromptAsync("Edit folder", "Folder name", initialValue: item.Title);
            if (title is null) return;
            try { store.Update(item.Id, item.ParentId, title, null); changed(); Render(); }
            catch (Exception ex) { status.Text = ex.Message; }
        }
        else if (Uri.TryCreate(item.Url, UriKind.Absolute, out var uri))
            await Navigation.PushModalAsync(new BookmarkEditorPage(store, uri, item, () => { changed(); Render(); }));
    }

    private async Task DeleteAsync(BookmarkItem item)
    {
        if (!await DisplayAlertAsync("Delete bookmark", $"Delete {item.Title} and any contents?", "Delete", "Cancel")) return;
        try { store.Remove(item.Id); changed(); Render(); }
        catch (Exception ex) { status.Text = ex.Message; }
    }

    private async Task ImportAsync()
    {
        try
        {
            var file = await FilePicker.Default.PickAsync(new PickOptions { PickerTitle = "Import bookmarks HTML" });
            if (file is null) return;
            using var input = await file.OpenReadAsync();
            using var bytes = new MemoryStream();
            var buffer = new byte[81920];
            int count;
            while ((count = await input.ReadAsync(buffer)) > 0)
            {
                if (bytes.Length + count > 20 * 1024 * 1024) throw new InvalidDataException("Bookmark file is too large.");
                await bytes.WriteAsync(buffer.AsMemory(0, count));
            }
            var imported = store.ImportHtml(bytes.ToArray());
            changed(); Render(); status.Text = $"Imported {imported} items.";
        }
        catch (Exception ex) { status.Text = $"Import failed: {ex.Message}"; }
    }

    private async Task ExportAsync()
    {
        try
        {
            if (Window?.Handler?.PlatformView is not Microsoft.UI.Xaml.Window native) throw new InvalidOperationException("Window is unavailable.");
            var picker = new Windows.Storage.Pickers.FileSavePicker { SuggestedFileName = "bookmarks" };
            picker.FileTypeChoices.Add("HTML", new List<string> { ".html" });
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(native));
            var file = await picker.PickSaveFileAsync();
            if (file is null) return;
            await Windows.Storage.FileIO.WriteTextAsync(file, store.ExportHtml());
            status.Text = "Bookmarks exported.";
        }
        catch (Exception ex) { status.Text = $"Export failed: {ex.Message}"; }
    }
}
