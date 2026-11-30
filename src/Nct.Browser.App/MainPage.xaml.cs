using Nct.Browser.Core;
using Nct.Browser.Core.Lexbor;
using Nct.Browser.Rendering;
using SkiaSharp.Views.Maui;

namespace Nct.Browser.App;

/// <summary>
/// The shell v1: a URL bar over a single Skia surface. All page state lives in
/// BrowserPageView (Core session + Rendering pipeline); this page only routes
/// navigation requests in and paint requests out. Layout runs in device pixels
/// for now (no DIP scaling), and there is no scrolling yet — the page paints
/// from its top, which the status line reports honestly via the content height.
/// </summary>
public partial class MainPage : ContentPage
{
    private readonly BrowserPageView view;

    public MainPage()
    {
        InitializeComponent();
        view = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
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
            StatusLabel.Text = diagnostics.Count > 0
                ? $"{view.CurrentUri} — {diagnostics.Count} import diagnostic(s)"
                : $"{view.CurrentUri}";
        }
        catch (Exception ex)
        {
            StatusLabel.Text = $"Failed: {ex.Message}";
        }
        Surface.InvalidateSurface();
    }

    private void OnPaintSurface(object? sender, SKPaintSurfaceEventArgs e)
    {
        view.Paint(e.Surface.Canvas, e.Info.Width);
        if (view.Layout is { } layout)
            StatusLabel.Text = $"{view.CurrentUri} — {layout.Fragments.Count} fragments, content height {(int)Math.Ceiling(layout.ContentHeight)}px";
    }
}
