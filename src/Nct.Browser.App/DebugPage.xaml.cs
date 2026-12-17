using Nct.Browser.Core.Debug;

namespace Nct.Browser.App;

/// <summary>
/// The browser's debug window: every tab reads the live page through
/// DebugInfo, the same collectors the debug HTTP server uses, so the window
/// and the server can never disagree. It refreshes once a second while open.
/// New subsystems add a tab here as they land — the debug system is built
/// along the way, with the browser.
///
/// The State, DOM, Fragments and Styles tabs are split vertically: NCT
/// Browser on top, the Chrome for Testing reference (ChromeRef, over CDP)
/// below, in the same text shapes, so the two are read against each other.
/// </summary>
public partial class DebugPage : ContentPage
{
    private static readonly HashSet<string> SplitTabs = new() { "State", "DOM", "Fragments", "Styles" };

    private string tab = "State";
    private bool timerRunning;
    private int refreshSeq;
    private bool chromeFetchInFlight;

    public DebugPage()
    {
        InitializeComponent();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        RefreshTab();
        if (timerRunning) return;
        timerRunning = true;
        Dispatcher.StartTimer(TimeSpan.FromSeconds(1), () =>
        {
            if (!timerRunning) return false;
            if (!EvalEntry.IsFocused) RefreshTab();
            return true;
        });
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        timerRunning = false;
    }

    private void OnTab(object? sender, EventArgs e)
    {
        tab = ((Button)sender!).Text;
        RefreshTab();
    }

    private void OnRefresh(object? sender, EventArgs e) => RefreshTab();

    private async void RefreshTab()
    {
        var view = DebugBridge.Current.View;
        var isRender = tab == "Render";
        var split = !isRender && SplitTabs.Contains(tab);
        TextGrid.IsVisible = !isRender;
        RenderScroll.IsVisible = isRender;
        NctHeader.IsVisible = split;
        ChromeHeader.IsVisible = split;
        ChromeContent.IsVisible = split;
        TextGrid.RowDefinitions[0] = new RowDefinition(split ? GridLength.Auto : new GridLength(0));
        TextGrid.RowDefinitions[2] = new RowDefinition(split ? GridLength.Auto : new GridLength(0));
        TextGrid.RowDefinitions[3] = new RowDefinition(split ? GridLength.Star : new GridLength(0));
        try
        {
            if (isRender)
            {
                if (view?.Layout is null) { RenderCaption.Text = "(no layout to render)"; RenderImage.Source = null; return; }
                var width = Math.Max(320, view.LastViewportWidth);
                var png = view.RenderPng(width);
                RenderImage.Source = ImageSource.FromStream(() => new MemoryStream(png));
                RenderCaption.Text = $"Pipeline render at {width:F0}px wide — what the engine produces, independent of the on-screen surface.";
                return;
            }
            Content.Text = tab switch
            {
                "State" => DebugInfo.StateText(view),
                "DOM" => DebugInfo.DomDump(view),
                "Fragments" => DebugInfo.FragmentDump(view),
                "Styles" => DebugInfo.StylesDump(view),
                "Diagnostics" => DebugInfo.DiagnosticsText(view),
                "Log" => DebugInfo.LogText(),
                _ => "",
            };
        }
        catch (Exception ex)
        {
            Content.Text = $"debug view failed: {ex.GetType().Name}: {ex.Message}";
            BrowserDebugLog.LogException("debug-window", ex);
        }

        if (!split || chromeFetchInFlight) return;
        chromeFetchInFlight = true;
        var forTab = tab;
        var seq = ++refreshSeq;
        try
        {
            var chromeText = await ChromeRef.ForTabAsync(forTab);
            if (seq == refreshSeq && tab == forTab) ChromeContent.Text = chromeText;
        }
        finally { chromeFetchInFlight = false; }
    }

    private void OnEval(object? sender, EventArgs e)
    {
        var view = DebugBridge.Current.View;
        var script = EvalEntry.Text;
        if (view is null || string.IsNullOrWhiteSpace(script)) return;
        TextGrid.IsVisible = true;
        RenderScroll.IsVisible = false;
        try
        {
            var result = view.Evaluate(script);
            Content.Text = $"eval: {script}\n→ {(result is null ? "null/undefined" : $"{result} ({result.GetType().Name})")}";
            BrowserDebugLog.Log("debug-window", $"eval {script} -> {result}");
        }
        catch (Exception ex)
        {
            Content.Text = $"eval: {script}\n→ threw {ex.GetType().Name}: {ex.Message}";
        }
    }
}
