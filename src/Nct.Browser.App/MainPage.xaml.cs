using Nct.Browser.Core;
using Nct.Browser.Core.Debug;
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
    private bool autoLoaded;
    private double lastPaintWidth, lastPaintHeight;

    public MainPage()
    {
        InitializeComponent();
        var pageCapabilities = Environment.GetEnvironmentVariable("NCT_ALLOW_PAGE_NETWORK") == "1"
            ? new PageCapabilities([PageCapability.Network]) : PageCapabilities.None;
        view = new BrowserPageView(new BrowserSession(new LexborHtmlParser()), pageCapabilities: pageCapabilities);
        var tap = new TapGestureRecognizer();
        tap.Tapped += OnSurfaceTapped;
        Surface.GestureRecognizers.Add(tap);
        DebugBridge.Current.View = view;
        DebugBridge.Current.Navigate = uri => NavigateToAsync(uri, push: true);
        DebugBridge.Current.SurfaceSize = () => (lastPaintWidth, lastPaintHeight);
        AttachKeyboardCapture();
        BrowserDebugLog.Log("shell", "main page created; debug bridge registered");
    }

    // Physical keyboard for form controls: the canvas's native element
    // takes keyboard focus when a control is focused (see the tap
    // handler); editing keys arrive as KeyDown, characters as
    // CharacterReceived, and both route into the view's control host —
    // the same SendKey/InsertText the debug endpoints drive.
    private void AttachKeyboardCapture()
    {
        Surface.HandlerChanged += (_, _) =>
        {
            if (Surface.Handler?.PlatformView is Microsoft.UI.Xaml.UIElement element)
            {
                element.IsTabStop = true;
                element.KeyDown += OnNativeKeyDown;
                element.CharacterReceived += OnNativeCharacterReceived;
            }
        };
    }

    private void OnNativeKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        bool shift = (Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Shift) & Windows.UI.Core.CoreVirtualKeyStates.Down) == Windows.UI.Core.CoreVirtualKeyStates.Down;
        var key = e.Key switch
        {
            Windows.System.VirtualKey.Back => "Backspace",
            Windows.System.VirtualKey.Delete => "Delete",
            Windows.System.VirtualKey.Left => shift ? "Shift+ArrowLeft" : "ArrowLeft",
            Windows.System.VirtualKey.Right => shift ? "Shift+ArrowRight" : "ArrowRight",
            Windows.System.VirtualKey.Home => shift ? "Shift+Home" : "Home",
            Windows.System.VirtualKey.End => shift ? "Shift+End" : "End",
            Windows.System.VirtualKey.Escape => "Escape",
            Windows.System.VirtualKey.Enter => "Enter",
            // Space reaches a text input as a character (below); here it
            // only activates a focused button.
            Windows.System.VirtualKey.Space when !view.FocusedIsTextInput => " ",
            _ => null,
        };
        if (key is not null && view.SendKey(key)) { e.Handled = true; Surface.InvalidateSurface(); }
    }

    private void OnNativeCharacterReceived(object sender, Microsoft.UI.Xaml.Input.CharacterReceivedRoutedEventArgs e)
    {
        var ch = e.Character;
        if (ch >= ' ' && ch != '' && view.InsertText(ch.ToString())) Surface.InvalidateSurface();
    }

    private void FocusCanvasForKeys()
    {
        if (Surface.Handler?.PlatformView is Microsoft.UI.Xaml.UIElement element)
            element.Focus(Microsoft.UI.Xaml.FocusState.Programmatic);
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        // Pump the page's script tasks (timers) while the shell is up; a
        // task that changed the document makes the next paint relayout.
        Dispatcher.StartTimer(TimeSpan.FromMilliseconds(100), () =>
        {
            try { if (view.PumpScriptTasks() > 0) Surface.InvalidateSurface(); }
            catch (Exception ex) { BrowserDebugLog.LogException("shell", ex); }
            return true;
        });
        if (autoLoaded) return;
        autoLoaded = true;
        var text = UrlEntry.Text?.Trim();
        if (!string.IsNullOrEmpty(text) && Uri.TryCreate(text, UriKind.Absolute, out var uri))
        {
            BrowserDebugLog.Log("shell", $"auto-loading start page {uri}");
            _ = NavigateToAsync(uri, push: true);
        }
    }

    private void SetStatus(string text)
    {
        StatusLabel.Text = text;
        DebugBridge.Current.StatusText = text;
    }

    private void OnDebug(object? sender, EventArgs e)
    {
        if (DebugBridge.Current.DebugWindow is { } existing)
        {
            Application.Current?.ActivateWindow(existing);
            return;
        }
        var window = new Window(new DebugPage()) { Title = "NCT Browser — Debug", Width = 900, Height = 700 };
        window.Destroying += (_, _) => DebugBridge.Current.DebugWindow = null;
        DebugBridge.Current.DebugWindow = window;
        Application.Current?.OpenWindow(window);
        BrowserDebugLog.Log("shell", "debug window opened");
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
        SetStatus($"Loading {uri}…");
        try
        {
            var diagnostics = await view.NavigateAsync(uri);
            var scriptDiagnostics = await view.RunScriptsAsync();
            var notes = diagnostics.Count + view.StyleDiagnostics.Count + view.ImageDiagnostics.Count + scriptDiagnostics.Count;
            SetStatus(notes > 0 ? $"{view.CurrentUri} — {notes} diagnostic(s)" : $"{view.CurrentUri}");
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
            SetStatus($"Failed: {ex.Message}");
            BrowserDebugLog.LogException("shell", ex);
        }
        BackButton.IsEnabled = historyIndex > 0;
        ForwardButton.IsEnabled = historyIndex < history.Count - 1;
        appliedContentHeight = -1;
        // Invalidate FIRST and scroll unawaited: ScrollToAsync(0, 0) never
        // completes when the view is already at the origin (observed live —
        // the await parked here, the surface was never invalidated, and
        // navigated pages kept the previous paint / no paint at all).
        BrowserDebugLog.Log("shell", $"navigation settled; invalidating surface (heightRequest={Surface.HeightRequest})");
        Surface.InvalidateSurface();
        _ = Scroller.ScrollToAsync(0, 0, false);
    }

    private void OnPaintSurface(object? sender, SKPaintSurfaceEventArgs e)
    {
        try
        {
            lastPaintWidth = e.Info.Width;
            lastPaintHeight = e.Info.Height;
            view.Paint(e.Surface.Canvas, e.Info.Width);
            if (view.Layout is { } layout)
            {
                // The window area around the canvas takes the page's own
                // background, so a short page doesn't sit on white.
                var bg = view.PageBackground();
                var mauiBg = new Color(bg.Red / 255f, bg.Green / 255f, bg.Blue / 255f, bg.Alpha / 255f);
                if (BackgroundColor != mauiBg) BackgroundColor = mauiBg;
                if (Scroller.BackgroundColor != mauiBg) Scroller.BackgroundColor = mauiBg;
                SetStatus($"{view.CurrentUri} — {layout.Fragments.Count} fragments, content height {(int)Math.Ceiling(layout.ContentHeight)}px");
                BrowserDebugLog.Log("paint", $"surface {e.Info.Width}x{e.Info.Height} dips {Surface.Width:F0}x{Surface.Height:F0} fragments={layout.Fragments.Count} contentHeight={layout.ContentHeight:F1}");
                var heightDips = Math.Ceiling(layout.ContentHeight / Density);
                if (Math.Abs(heightDips - appliedContentHeight) > 1)
                {
                    appliedContentHeight = heightDips;
                    Surface.HeightRequest = heightDips;
                }
            }
            else BrowserDebugLog.Log("paint", $"surface {e.Info.Width}x{e.Info.Height} — no layout yet");
        }
        catch (Exception ex)
        {
            BrowserDebugLog.LogException("paint", ex);
            SetStatus($"Paint failed: {ex.Message}");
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
        if (view.FocusedControlId is not null)
        {
            // The tap landed on a control: it has the page's focus, so
            // give the canvas the keyboard.
            FocusCanvasForKeys();
            Surface.InvalidateSurface();
            return;
        }
        if (view.HitTestLink(x, y) is { } link && Uri.TryCreate(link, UriKind.Absolute, out var uri))
        {
            UrlEntry.Text = link;
            _ = NavigateToAsync(uri, push: true);
        }
        else Surface.InvalidateSurface();
    }
}
