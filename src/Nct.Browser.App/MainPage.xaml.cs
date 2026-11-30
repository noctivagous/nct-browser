using Nct.Browser.Core;
using Nct.Browser.Core.Lexbor;
using Nct.Browser.Rendering;
using SkiaSharp.Views.Maui;

namespace Nct.Browser.App;

/// <summary>
/// The shell: a URL bar with back/forward over a scrollable Skia surface. All
/// page state lives in BrowserPageView (Core session + Rendering pipeline);
/// this page only routes navigation in, paint out, and taps back into click
/// dispatch and link navigation. History is a plain list plus an index: Go
/// and link taps push (truncating the forward entries), Back/Forward just
/// move the index. The canvas is as tall as the laid-out page, so the
/// ScrollView provides scrolling with no input plumbing of our own. A tap
/// first dispatches a DOM click through the page's scripts; only when no
/// listener prevents the default does an enclosing link navigate.
/// </summary>
public partial class MainPage : ContentPage
{
    private readonly BrowserPageView view;
    private readonly List<Uri> history = [];
    private int historyIndex = -1;
    private double appliedContentHeight = -1;

    public MainPage()
    {
        InitializeComponent();
        view = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        var tap = new TapGestureRecognizer();
        tap.Tapped += OnSurfaceTapped;
        Surface.GestureRecognizers.Add(tap);
    }

    private static double Density
    {
        get
        {
            var density = DeviceDisplay.Current.MainDisplayInfo.Density;
            return density > 0 ? density : 1;
        }
    }

    private void OnGo(object? sender, EventArgs e)
    {
        var text = UrlEntry.Text?.Trim();
        if (string.IsNullOrEmpty(text)) return;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri))
            uri = new Uri("https://" + text);
        _ = NavigateToAsync(uri, push: true);
    }

    private void OnBack(object? sender, EventArgs e)
    {
        if (historyIndex <= 0) return;
        historyIndex--;
        _ = NavigateToAsync(history[historyIndex], push: false);
    }

    private void OnForward(object? sender, EventArgs e)
    {
        if (historyIndex >= history.Count - 1) return;
        historyIndex++;
        _ = NavigateToAsync(history[historyIndex], push: false);
    }

    private async Task NavigateToAsync(Uri uri, bool push)
    {
        StatusLabel.Text = $"Loading {uri}…";
        try
        {
            var diagnostics = await view.NavigateAsync(uri);
            var scriptDiagnostics = await view.RunScriptsAsync();
            var notes = diagnostics.Count + view.StyleDiagnostics.Count + view.ImageDiagnostics.Count + scriptDiagnostics.Count;
            StatusLabel.Text = notes > 0 ? $"{view.CurrentUri} — {notes} diagnostic(s)" : $"{view.CurrentUri}";
            if (view.CurrentUri is { } finalUri)
            {
                UrlEntry.Text = finalUri.ToString();
                if (push)
                {
                    history.RemoveRange(historyIndex + 1, history.Count - historyIndex - 1);
                    history.Add(finalUri);
                    historyIndex = history.Count - 1;
                }
            }
        }
        catch (Exception ex)
        {
            StatusLabel.Text = $"Failed: {ex.Message}";
        }
        BackButton.IsEnabled = historyIndex > 0;
        ForwardButton.IsEnabled = historyIndex < history.Count - 1;
        appliedContentHeight = -1;
        await Scroller.ScrollToAsync(0, 0, false);
        Surface.InvalidateSurface();
    }

    private void OnPaintSurface(object? sender, SKPaintSurfaceEventArgs e)
    {
        view.Paint(e.Surface.Canvas, e.Info.Width);
        if (view.Layout is { } layout)
        {
            StatusLabel.Text = $"{view.CurrentUri} — {layout.Fragments.Count} fragments, content height {(int)Math.Ceiling(layout.ContentHeight)}px";
            var heightDips = Math.Ceiling(layout.ContentHeight / Density);
            if (Math.Abs(heightDips - appliedContentHeight) > 1)
            {
                appliedContentHeight = heightDips;
                Surface.HeightRequest = heightDips;
            }
        }
    }

    private void OnSurfaceTapped(object? sender, TappedEventArgs e)
    {
        var position = e.GetPosition(Surface);
        if (position is null) return;
        double x = position.Value.X * Density, y = position.Value.Y * Density;
        if (view.DispatchClick(x, y))
        {
            Surface.InvalidateSurface();
            return; // a listener prevented the default action
        }
        if (view.HitTestLink(x, y) is { } link && Uri.TryCreate(link, UriKind.Absolute, out var uri))
        {
            UrlEntry.Text = link;
            _ = NavigateToAsync(uri, push: true);
        }
        else Surface.InvalidateSurface();
    }
}
