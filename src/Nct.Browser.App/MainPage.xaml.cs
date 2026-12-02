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
    private bool paintFailed;
    private double lastPaintWidth, lastPaintHeight;
    private string? imeHostNodeId;
    private bool imeSyncing;
    private string activityContents = "";
    private readonly HashSet<string> expandedActivityGroups = new(StringComparer.Ordinal);
    private TraceSnapshot? activitySnapshot;

    /// <summary>The live shell page, for the debug server's IME-host
    /// endpoint.</summary>
    public static MainPage? Current { get; private set; }

    public MainPage()
    {
        InitializeComponent();
        if (LaunchOptions.Current.Url is { } initialUrl) UrlEntry.Text = initialUrl.AbsoluteUri;
        Current = this;
        // Page network access is the product default: pages load
        // their subresources without a special launch setting. The
        // environment variable is the explicit opt-out —
        // NCT_ALLOW_PAGE_NETWORK=0 runs with the capability denied
        // (the denied-path configuration the checks exercise). See
        // docs/page-network-access.md.
        var pageCapabilities = Environment.GetEnvironmentVariable("NCT_ALLOW_PAGE_NETWORK") == "0"
            ? PageCapabilities.None : new PageCapabilities([PageCapability.Network]);
        // The private-network gate's development override must
        // never be silent: when it is active, every rig transcript
        // and debug log shows it (docs/private-network-access-plan.md).
        if (PrivateNetworkGate.OverrideActive)
            BrowserDebugLog.Log("network", "NCT_ALLOW_PRIVATE_NETWORK=1: the private-network gate's denial is DISABLED for this session (development override)");
        // localStorage persists next to the debug log; the store is
        // the fetcher's, replaced here with the file-backed instance
        // (docs/page-network-access.md, Web Storage section).
        var appFetcher = new PageFetcher
        {
            Storage = new WebStorage(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "NctBrowser", "storage.json"))
        };
        view = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), appFetcher), pageCapabilities: pageCapabilities);
        // Progressive presentation: the surface repaints when a page
        // publishes and again as its images arrive, rather than only
        // when the whole navigation task settles. The events fire on
        // pipeline/collector threads; marshal to the UI thread.
        view.PagePublished += () => MainThread.BeginInvokeOnMainThread(() => Surface.InvalidateSurface());
        view.ContentChanged += () => MainThread.BeginInvokeOnMainThread(() => Surface.InvalidateSurface());
        var tap = new TapGestureRecognizer();
        tap.Tapped += OnSurfaceTapped;
        Surface.GestureRecognizers.Add(tap);
        // Pointer state feeds the dynamic pseudo-classes (:hover,
        // :active): the view hit-tests the position and re-runs the
        // cascade when the hovered or pressed element changes.
        var pointer = new PointerGestureRecognizer();
        pointer.PointerMoved += (_, e) => { if (e.GetPosition(Surface) is { } p && view.PointerMoved(p.X, p.Y)) Surface.InvalidateSurface(); };
        pointer.PointerPressed += (_, e) => { if (e.GetPosition(Surface) is { } p && view.PointerPressed(p.X, p.Y)) Surface.InvalidateSurface(); };
        pointer.PointerReleased += (_, _) => { if (view.PointerReleased()) Surface.InvalidateSurface(); };
        pointer.PointerExited += (_, _) => { if (view.PointerExited()) Surface.InvalidateSurface(); };
        Surface.GestureRecognizers.Add(pointer);
        DebugBridge.Current.View = view;
        DebugBridge.Current.Navigate = uri => NavigateToAsync(uri, push: true);
        DebugBridge.Current.SurfaceSize = () => (lastPaintWidth, lastPaintHeight);
        ImeEntry.TextChanged += OnImeHostTextChanged;
        ImeEditor.TextChanged += OnImeHostTextChanged;
        ImeEntry.Completed += (_, _) => { if (view.SendKey("Enter")) Surface.InvalidateSurface(); };
        ImeEntry.Unfocused += (_, _) => HideImeHost();
        ImeEditor.Unfocused += (_, _) => HideImeHost();
        Scroller.Scrolled += (_, _) => HideImeHost();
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
        Dispatcher.StartTimer(TimeSpan.FromMilliseconds(500), () =>
        {
            if (ActivityDrawer.IsVisible) RefreshActivity();
            return true;
        });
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

    private void RefreshActivity()
    {
        activitySnapshot = view.GetPipelineTrace();
        activityContents = DebugInfo.BuildText() + Environment.NewLine + (activitySnapshot?.ToText() ?? "No navigation trace yet.");
        RenderActivityTree();
    }

    private void RenderActivityTree()
    {
        ActivityTree.Children.Clear();
        if (activitySnapshot is null)
        {
            ActivityTree.Children.Add(new Label { Text = "No activity recorded yet.", TextColor = Colors.White });
            return;
        }
        var snapshot = activitySnapshot;
        var children = snapshot.Entries.GroupBy(entry => entry.ParentId ?? 0).ToDictionary(group => group.Key, group => group.ToArray());
        void AddNodes(int parent, int depth)
        {
            if (!children.TryGetValue(parent, out var nodes)) return;
            foreach (var node in nodes)
            {
                var key = $"{snapshot.Generation}:{node.Id}";
                var hasChildren = children.ContainsKey(node.Id);
                var expanded = expandedActivityGroups.Contains(key);
                var label = $"{(hasChildren ? (expanded ? "▾" : "▸") : "·")} {node.Name}  [{node.State}]  {node.DurationMs} ms" + (node.Detail is null ? "" : $" — {node.Detail}");
                if (hasChildren)
                {
                    var button = new Button { Text = label, Margin = new Thickness(depth * 12, 0, 0, 0) };
                    button.Clicked += (_, _) => { if (!expandedActivityGroups.Add(key)) expandedActivityGroups.Remove(key); RenderActivityTree(); };
                    ActivityTree.Children.Add(button);
                }
                else ActivityTree.Children.Add(new Label { Text = label, TextColor = Color.FromArgb("#E7EDF5"), FontSize = 12, Margin = new Thickness(depth * 12, 2, 0, 4) });
                if (hasChildren && expanded) AddNodes(node.Id, depth + 1);
            }
        }
        AddNodes(0, 0);
        if (snapshot.Dropped > 0) ActivityTree.Children.Add(new Label { Text = $"{snapshot.Dropped} operations omitted (trace limit).", TextColor = Colors.White });
    }

    private void OnActivity(object? sender, EventArgs e)
    {
        ActivityDrawer.IsVisible = !ActivityDrawer.IsVisible;
        if (ActivityDrawer.IsVisible) { AboutPanel.IsVisible = false; RefreshActivity(); }
    }

    /// <summary>The About / Build Info panel: this executable's
    /// baked-in provenance (DebugInfo.BuildText) and its own path,
    /// so what is running is identifiable from the app itself —
    /// see docs/builds-and-shortcuts.md.</summary>
    private void OnAbout(object? sender, EventArgs e)
    {
        AboutPanel.IsVisible = !AboutPanel.IsVisible;
        if (AboutPanel.IsVisible)
        {
            ActivityDrawer.IsVisible = false;
            AboutText.Text = DebugInfo.BuildText() + $"executable: {Environment.ProcessPath}";
        }
    }

    private async void OnCopyActivity(object? sender, EventArgs e)
    {
        try
        {
            RefreshActivity();
            await Clipboard.Default.SetTextAsync(activityContents);
            ActivityStatus.Text = "Copied · latest navigation";
        }
        catch (Exception ex)
        {
            ActivityStatus.Text = "Copy failed";
            BrowserDebugLog.LogException("activity", ex);
        }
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
        paintFailed = false;
        HideImeHost();
        SetStatus($"Loading {uri}…");
        try
        {
            if (uri.IsFile && uri != LaunchOptions.Current.Url)
                throw new InvalidOperationException("Local files can only be opened when specified at launch.");
            var diagnostics = uri.IsFile
                ? await view.LoadBytesAsync(await File.ReadAllBytesAsync(uri.LocalPath))
                : await view.NavigateAsync(uri);
            var scriptDiagnostics = view.ScriptDiagnostics;
            var notes = diagnostics.Count + view.StyleDiagnostics.Count + view.ImageDiagnostics.Count + scriptDiagnostics.Count;
            SetStatus(notes > 0 ? $"{view.CurrentUri} — {notes} diagnostic(s)" : $"{view.CurrentUri}");
            if ((view.CurrentUri ?? (uri.IsFile ? uri : null)) is { } finalUri)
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
        if (paintFailed) { e.Surface.Canvas.Clear(SkiaSharp.SKColors.White); return; }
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
            paintFailed = true;
            BrowserDebugLog.LogException("paint", ex);
            SetStatus($"Page rendering stopped: {ex.Message}. Navigate or reload to retry.");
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
        if (view.FocusedControlId is { } focusedId
            && view.GetControls().FirstOrDefault(c => c.NodeId == focusedId) is { Kind: "File" })
        {
            // A file control's activation is the platform picker; the
            // host holds the chosen name only, never the contents.
            _ = PickFileAsync(focusedId);
            Surface.InvalidateSurface();
            return;
        }
        if (view.FocusedIsTextInput)
        {
            // A text control has the page's focus: the native edit
            // host takes the keyboard (and the IME) over it.
            ShowImeHostForFocused();
            Surface.InvalidateSurface();
            return;
        }
        if (view.FocusedControlId is not null)
        {
            // The tap landed on a control: it has the page's focus, so
            // give the canvas the keyboard.
            HideImeHost();
            FocusCanvasForKeys();
            Surface.InvalidateSurface();
            return;
        }
        HideImeHost();
        if (view.HitTestLink(x, y) is { } link && Uri.TryCreate(link, UriKind.Absolute, out var uri))
        {
            UrlEntry.Text = link;
            _ = NavigateToAsync(uri, push: true);
        }
        else Surface.InvalidateSurface();
    }

    // ---- The platform IME host -----------------------------------
    // A real native edit control laid over the focused page control:
    // the OS input method composes into IT (its candidate window
    // anchors at the host's caret, which sits on the page control),
    // and its text mirrors back into the page through
    // SyncTextFromHost. Composition arrives as text changes; the
    // page-side composition event sequence is the view's own state
    // machine (driven by the debug endpoint), not this path.

    /// <summary>Shows the native edit host over the focused text
    /// control, seeded with its value and caret. Called from the
    /// tap handler and the debug server.</summary>
    public void ShowImeHostForFocused()
    {
        if (view.FocusedControlId is not { } id) { HideImeHost(); return; }
        var control = view.GetControls().FirstOrDefault(c => c.NodeId == id);
        if (control is not { Kind: "TextInput" or "TextArea" } || control.Box is not { } box || control.Disabled) { HideImeHost(); return; }
        imeHostNodeId = id;
        double x = box.X / Density - Scroller.ScrollX;
        double y = box.Y / Density - Scroller.ScrollY;
        double w = Math.Max(40, box.Width / Density), h = Math.Max(24, box.Height / Density);
        int caret = control.Caret >= 0 ? control.Caret : control.Value.Length;
        imeSyncing = true;
        if (control.Kind == "TextArea")
        {
            ImeEntry.IsVisible = false;
            ImeEditor.Text = control.Value;
            ImeEditor.WidthRequest = w; ImeEditor.HeightRequest = h;
            ImeEditor.TranslationX = x; ImeEditor.TranslationY = y;
            ImeEditor.CursorPosition = Math.Min(caret, control.Value.Length);
            ImeEditor.IsVisible = true;
            ImeEditor.Focus();
        }
        else
        {
            ImeEditor.IsVisible = false;
            ImeEntry.Text = control.Value;
            ImeEntry.WidthRequest = w; ImeEntry.HeightRequest = h;
            ImeEntry.TranslationX = x; ImeEntry.TranslationY = y;
            ImeEntry.CursorPosition = Math.Min(caret, control.Value.Length);
            ImeEntry.IsVisible = true;
            ImeEntry.Focus();
        }
        imeSyncing = false;
    }

    public void HideImeHost()
    {
        imeHostNodeId = null;
        ImeEntry.IsVisible = false;
        ImeEditor.IsVisible = false;
    }

    private void OnImeHostTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (imeSyncing || imeHostNodeId is not { } id) return;
        string text; int caret;
        if (sender == ImeEditor) { text = ImeEditor.Text ?? ""; caret = ImeEditor.CursorPosition; }
        else { text = ImeEntry.Text ?? ""; caret = ImeEntry.CursorPosition; }
        if (view.SyncTextFromHost(id, text, caret)) Surface.InvalidateSurface();
    }

    private static string? MediaTypeFor(string fileName) => System.IO.Path.GetExtension(fileName).ToLowerInvariant() switch
    {
        ".txt" or ".md" => "text/plain",
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".gif" => "image/gif",
        ".pdf" => "application/pdf",
        ".html" or ".htm" => "text/html",
        ".json" => "application/json",
        _ => null,
    };

    private async Task PickFileAsync(string nodeId)
    {
        try
        {
            var picked = await Microsoft.Maui.Storage.FilePicker.Default.PickAsync();
            if (picked is null) return;
            byte[]? bytes = null;
            try
            {
                using var stream = await picked.OpenReadAsync();
                if (stream.CanSeek && stream.Length <= 10 * 1024 * 1024)
                {
                    using var memory = new System.IO.MemoryStream();
                    await stream.CopyToAsync(memory);
                    bytes = memory.ToArray();
                }
            }
            catch (Exception ex) { BrowserDebugLog.LogException("filepicker-read", ex); }
            if (view.SetControlFile(nodeId, picked.FileName, bytes, MediaTypeFor(picked.FileName)))
                Surface.InvalidateSurface();
        }
        catch (Exception ex)
        {
            BrowserDebugLog.LogException("filepicker", ex);
        }
    }
}
