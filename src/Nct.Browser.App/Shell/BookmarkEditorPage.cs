namespace Nct.Browser.App.Shell;

/// <summary>Native editor shared by the star and bookmark manager.</summary>
internal sealed class BookmarkEditorPage : ContentPage
{
    private sealed record FolderOption(Guid? Id, string Label);

    public BookmarkEditorPage(BookmarkStore store, Uri url, BookmarkItem? existing, Action changed)
    {
        Title = existing is null ? "Add bookmark" : "Edit bookmark";
        var items = store.Read();
        var folders = new List<FolderOption> { new(null, "Bookmarks bar") };
        void AppendFolders(Guid? parent, string prefix)
        {
            foreach (var folder in items.Where(item => item.ParentId == parent && item.Url is null))
            {
                var label = prefix.Length == 0 ? folder.Title : prefix + " / " + folder.Title;
                folders.Add(new FolderOption(folder.Id, label));
                AppendFolders(folder.Id, label);
            }
        }
        AppendFolders(null, "");
        var name = new Entry { Text = existing?.Title ?? url.Host, Placeholder = "Name" };
        var address = new Entry { Text = existing?.Url ?? url.AbsoluteUri, Placeholder = "Address", Keyboard = Keyboard.Url };
        var picker = new Picker { Title = "Folder", ItemsSource = folders, ItemDisplayBinding = new Binding(nameof(FolderOption.Label)) };
        picker.SelectedIndex = Math.Max(0, folders.FindIndex(folder => folder.Id == existing?.ParentId));
        var error = new Label { TextColor = Colors.DarkRed, IsVisible = false };
        var save = new Button { Text = "Save" };
        save.Clicked += async (_, _) =>
        {
            try
            {
                var parent = (picker.SelectedItem as FolderOption)?.Id;
                if (!Uri.TryCreate(address.Text, UriKind.Absolute, out var editedUri)) throw new ArgumentException("Enter an absolute address.");
                if (existing is null) store.Add(parent, name.Text ?? "", editedUri.AbsoluteUri);
                else store.Update(existing.Id, parent, name.Text ?? "", editedUri.AbsoluteUri);
                changed();
                await Navigation.PopModalAsync();
            }
            catch (Exception ex) { error.Text = ex.Message; error.IsVisible = true; }
        };
        var cancel = new Button { Text = "Cancel" };
        cancel.Clicked += async (_, _) => await Navigation.PopModalAsync();
        var actions = new HorizontalStackLayout { Spacing = 8, Children = { save, cancel } };
        if (existing is not null)
        {
            var remove = new Button { Text = "Remove bookmark" };
            remove.Clicked += async (_, _) =>
            {
                try { store.Remove(existing.Id); changed(); await Navigation.PopModalAsync(); }
                catch (Exception ex) { error.Text = ex.Message; error.IsVisible = true; }
            };
            actions.Children.Add(remove);
        }
        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = 24, Spacing = 12,
                Children = { new Label { Text = Title, FontSize = 24 },
                    new Label { Text = "Name" }, name, new Label { Text = "Address" }, address,
                    new Label { Text = "Folder" }, picker, error, actions }
            }
        };
    }
}
