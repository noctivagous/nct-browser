namespace Nct.Browser.App.Shell;

/// <summary>Native download list and controls.</summary>
internal sealed class DownloadsPage : ContentPage
{
    private readonly DownloadManager manager;
    private readonly Func<string, Guid, Task> execute;
    private readonly VerticalStackLayout rows = new() { Spacing = 8 };
    private readonly Label status = new();

    public DownloadsPage(DownloadManager manager, Func<string, Guid, Task> execute)
    {
        this.manager = manager;
        this.execute = execute;
        Title = "Downloads";
        var close = new Button { Text = "Close" };
        close.Clicked += async (_, _) => await Navigation.PopModalAsync();
        Content = new Grid
        {
            Padding = 20,
            RowDefinitions = new RowDefinitionCollection { new() { Height = GridLength.Auto }, new() { Height = GridLength.Star }, new() { Height = GridLength.Auto } },
            Children = { new HorizontalStackLayout { Spacing = 12, Children = { new Label { Text = "Downloads", FontSize = 24 }, close } },
                new ScrollView { Content = rows }, status }
        };
        var grid = (Grid)Content;
        grid.SetRow(grid.Children[1], 1);
        Grid.SetRow(status, 2);
    }

    protected override void OnAppearing() { base.OnAppearing(); manager.Changed += OnChanged; Render(); }
    protected override void OnDisappearing() { manager.Changed -= OnChanged; base.OnDisappearing(); }
    private void OnChanged(DownloadRecord record) => MainThread.BeginInvokeOnMainThread(Render);

    private void Render()
    {
        rows.Children.Clear();
        var records = manager.Records;
        if (records.Count == 0) { rows.Children.Add(new Label { Text = "No downloads yet." }); return; }
        foreach (var record in records)
        {
            var size = record.Total is { } total ? $"{record.Received:N0} / {total:N0} bytes" : $"{record.Received:N0} bytes";
            var description = new Label { Text = $"{Path.GetFileName(record.FilePath)} — {record.State} — {size}" +
                (string.IsNullOrEmpty(record.Error) ? "" : $"\n{record.Error}") };
            var actions = new HorizontalStackLayout { Spacing = 6 };
            void AddAction(string label, string command)
            {
                var button = new Button { Text = label };
                button.Clicked += async (_, _) =>
                {
                    try { await execute(command, record.Id); status.Text = ""; }
                    catch (Exception ex) { status.Text = ex.Message; }
                };
                actions.Children.Add(button);
            }
            if (record.State == DownloadState.Active) AddAction("Cancel", "Download.Cancel");
            if (record.State is DownloadState.Canceled or DownloadState.Failed && record.CanResume && record.Received > 0) AddAction("Resume", "Download.Resume");
            if (record.State == DownloadState.Blocked)
            {
                var keep = new Button { Text = "Keep file" };
                keep.Clicked += async (_, _) =>
                {
                    if (!await DisplayAlertAsync("Keep blocked file?", "This file type can run software. Keep it only if you trust its source.", "Keep", "Cancel")) return;
                    try { await execute("Download.Keep", record.Id); }
                    catch (Exception ex) { status.Text = ex.Message; }
                };
                actions.Children.Add(keep);
            }
            AddAction("Show in folder", "Download.ShowFolder");
            rows.Children.Add(new VerticalStackLayout { Spacing = 3, Children = { description, actions } });
        }
    }
}
