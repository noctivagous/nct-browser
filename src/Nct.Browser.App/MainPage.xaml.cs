using Nct.Browser.Core;
using Nct.Browser.Core.Lexbor;
using Nct.Browser.Rendering;
using SkiaSharp.Views.Maui;

namespace Nct.Browser.App;

/// <summary>
/// The shell: a URL bar over a scrollable Skia surface. All page state lives in
/// BrowserPageView (Core session + Rendering pipeline); this page only routes
/// navigation in, paint out, and taps back into link navigation. The canvas is
/// as tall as the laid-out page (in device pixels, converted to DIPs for the
/// HeightRequest), so the ScrollView provides wheel/trackpad scrolling with no
/// input plumbing of our own. Scripts run after each navigation.
/// </summary>
public partial class MainPage : ContentPage
{
    private readonly BrowserPageView view;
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

    private async void OnGo(object? sender, EventArgs e)
    {
        var text = UrlEntry.Text?.Trim();
        if (string.IsNullOrEmpty(text)) return;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri))
            uri = new Uri("https://" + text);
        StatusLabel.Text = $"Loading {uri}…";
        try
        {
            var diagnostics = await view.NavigateAsync(uri);
            var scriptDiagnostics = await view.RunScriptsAsync();
            var notes = diagnostics.Count + view.StyleDiagnostics.Count + scriptDiagnostics.Count;
            StatusLabel.Text = notes > 0 ? $"{view.CurrentUri} — {notes} diagnostic(s)" : $"{view.CurrentUri}";
        }
        catch (Exception ex)
        {
            StatusLabel.Text = $"Failed: {ex.Message}";
        }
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
        var link = view.HitTestLink(position.Value.X * Density, position.Value.Y * Density);
        if (link is null) return;
        UrlEntry.Text = link;
        OnGo(this, EventArgs.Empty);
    }
}
