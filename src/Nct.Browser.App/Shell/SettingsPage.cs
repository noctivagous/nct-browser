namespace Nct.Browser.App.Shell;

internal sealed record ClearDataSelection(bool History, bool Omnibox, bool SiteData);

/// <summary>Native profile settings and clear-browsing-data controls.</summary>
internal sealed class SettingsPage : ContentPage
{
    private sealed record SearchChoice(string Label, string? Template);
    private static readonly SearchChoice[] SearchChoices =
    [
        new("DuckDuckGo", "https://duckduckgo.com/?q={query}"),
        new("Google", "https://www.google.com/search?q={query}"),
        new("Bing", "https://www.bing.com/search?q={query}"),
        new("Custom", null)
    ];

    public SettingsPage(SettingsStore store, BrowserSettings current, Action<BrowserSettings> changed,
        Func<ClearDataSelection, Task> clearData)
    {
        Title = "Settings";
        var search = new Picker { Title = "Default search engine", ItemsSource = SearchChoices, ItemDisplayBinding = new Binding(nameof(SearchChoice.Label)) };
        var index = Array.FindIndex(SearchChoices, choice => choice.Template == current.SearchUrlTemplate);
        search.SelectedIndex = index < 0 ? SearchChoices.Length - 1 : index;
        var customSearch = new Entry { Text = current.SearchUrlTemplate, Placeholder = "https://example.com/search?q={query}", Keyboard = Keyboard.Url };
        customSearch.IsVisible = search.SelectedIndex == SearchChoices.Length - 1;
        search.SelectedIndexChanged += (_, _) => customSearch.IsVisible = search.SelectedIndex == SearchChoices.Length - 1;

        var startup = new Picker { Title = "Startup", ItemsSource = new[] { "Restore previous session", "Open a new tab" } };
        startup.SelectedIndex = current.StartupBehavior == "new-tab" ? 1 : 0;
        var appearance = new Picker { Title = "Appearance", ItemsSource = new[] { "System", "Light", "Dark" } };
        appearance.SelectedIndex = current.Appearance switch { "light" => 1, "dark" => 2, _ => 0 };
        var downloadFolder = new Entry { Text = string.IsNullOrEmpty(current.DownloadFolder) ? DefaultDownloadFolder() : current.DownloadFolder, Placeholder = "Download folder" };
        var chooseFolder = new Button { Text = "Choose folder" };
        var status = new Label();
        chooseFolder.Clicked += async (_, _) =>
        {
            try
            {
                if (Window?.Handler?.PlatformView is not Microsoft.UI.Xaml.Window native) throw new InvalidOperationException("Window is unavailable.");
                var picker = new Windows.Storage.Pickers.FolderPicker();
                picker.FileTypeFilter.Add("*");
                WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(native));
                var selected = await picker.PickSingleFolderAsync();
                if (selected is not null) downloadFolder.Text = selected.Path;
            }
            catch (Exception ex) { status.Text = $"Could not select folder: {ex.Message}"; }
        };
        var save = new Button { Text = "Save settings" };
        save.Clicked += (_, _) =>
        {
            try
            {
                var selected = search.SelectedItem as SearchChoice;
                var next = new BrowserSettings(selected?.Template ?? customSearch.Text ?? "", startup.SelectedIndex == 1 ? "new-tab" : "restore",
                    appearance.SelectedIndex switch { 1 => "light", 2 => "dark", _ => "system" }, downloadFolder.Text?.Trim() ?? "");
                store.Write(next);
                changed(next);
                status.Text = "Settings saved.";
            }
            catch (Exception ex) { status.Text = $"Settings not saved: {ex.Message}"; }
        };
        var history = new CheckBox();
        var omnibox = new CheckBox();
        var siteData = new CheckBox();
        var clear = new Button { Text = "Clear selected data" };
        clear.Clicked += async (_, _) =>
        {
            var selection = new ClearDataSelection(history.IsChecked, omnibox.IsChecked, siteData.IsChecked);
            if (!selection.History && !selection.Omnibox && !selection.SiteData) { status.Text = "Select data to clear."; return; }
            if (!await DisplayAlertAsync("Clear browsing data", "Clear the selected data? This cannot be undone.", "Clear", "Cancel")) return;
            try
            {
                clear.IsEnabled = false;
                await clearData(selection);
                history.IsChecked = omnibox.IsChecked = siteData.IsChecked = false;
                status.Text = "Selected data cleared.";
            }
            catch (Exception ex) { status.Text = $"Some data could not be cleared: {ex.Message}"; }
            finally { clear.IsEnabled = true; }
        };
        var close = new Button { Text = "Close" };
        close.Clicked += async (_, _) => await Navigation.PopModalAsync();
        static View CheckRow(CheckBox box, string text) => new HorizontalStackLayout
        {
            Spacing = 6, Children = { box, new Label { Text = text, VerticalOptions = LayoutOptions.Center } }
        };
        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = 24, Spacing = 10,
                Children =
                {
                    new Label { Text = "Settings", FontSize = 24 },
                    new Label { Text = "Default search engine" }, search, customSearch,
                    new Label { Text = "Startup" }, startup,
                    new Label { Text = "Appearance" }, appearance,
                    new Label { Text = "Downloads folder" }, downloadFolder, chooseFolder, save,
                    new Label { Text = "Clear browsing data", FontSize = 20 },
                    CheckRow(history, "Browsing history"), CheckRow(omnibox, "Omnibox recent entries"),
                    CheckRow(siteData, "Cookies and web storage"), clear, status, close
                }
            }
        };
    }

    internal static string DefaultDownloadFolder() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
}
