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
    private double appliedContentHeight = -1;
    private double appliedSurfaceHeight = -1;
    private double appliedContentWidth = -1;
    private double appliedSurfaceWidth = -1;

    /// <summary>The surface is viewport-sized: it covers the visible band
    /// (or the whole document when the document is shorter). The host grid
    /// carries the document height so the ScrollView scrolls the full
    /// extent; the surface sticks to the viewport via TranslationY.</summary>
    // Conditional scrollbar visibility (scrolling programme, 2026-12-03):
    // a bar is shown exactly when the corresponding scroll range is
    // nonzero — MAUI's ScrollBarVisibility.Always would show one even
    // when the content fits, so visibility is driven from the measured
    // overflow and refreshed whenever the layout or the viewport
    // changes. Horizontal overflow is the layout's SCROLLABLE
    // overflow rect (Report 5, WS3): computed by layout from border
    // boxes, so ink overflow (shadows, outlines) cannot create a
    // scroll range. Layouts that predate the field fall back to the
    // widest fragment's right edge, as before.
    private object? scrollBarLayoutSeen;
    private double contentWidthDips;

    private void UpdateScrollBarVisibility()
    {
        if (view.Layout is not { } layout) return;
        if (!ReferenceEquals(scrollBarLayoutSeen, layout))
        {
            scrollBarLayoutSeen = layout;
            if (layout.ScrollableOverflow.Width > 0)
            {
                contentWidthDips = layout.ScrollableOverflow.Width / Density;
            }
            else
            {
                double maxRight = 0;
                foreach (var fragment in layout.Fragments)
                {
                    var right = fragment.BorderBox.X + fragment.BorderBox.Width;
                    if (right > maxRight) maxRight = right;
                }
                contentWidthDips = maxRight / Density;
            }
        }
        var wantV = layout.ContentHeight / Density > Scroller.Height + 1 ? ScrollBarVisibility.Always : ScrollBarVisibility.Never;
        var wantH = contentWidthDips > Scroller.Width + 1 ? ScrollBarVisibility.Always : ScrollBarVisibility.Never;
        if (Scroller.VerticalScrollBarVisibility != wantV || Scroller.HorizontalScrollBarVisibility != wantH)
        {
            // Scrollbar transitions are logged (scrolling programme,
            // 2026-12-03): the incident investigation found this path
            // logged nothing, which made a whole class of feedback
            // mechanisms unobservable. Transitions are rare.
            BrowserDebugLog.Log("scrollbar", $"visibility {Scroller.VerticalScrollBarVisibility}/{Scroller.HorizontalScrollBarVisibility} -> {wantV}/{wantH} contentH={layout.ContentHeight / Density:F0} contentW={contentWidthDips:F0} viewport={Scroller.Width:F0}x{Scroller.Height:F0} gen={view.CurrentGeneration}");
            Scroller.VerticalScrollBarVisibility = wantV;
            Scroller.HorizontalScrollBarVisibility = wantH;
        }
    }

    private bool ApplySurfaceHeight(string reason = "paint")
    {
        double viewport = Scroller.Height > 0 ? Scroller.Height : 600;
        double want = appliedContentHeight > 0 ? Math.Min(viewport, appliedContentHeight) : viewport;
        if (Math.Abs(want - appliedSurfaceHeight) > 1)
        {
            // Surface size changes are logged with their call site
            // (scrolling programme, 2026-12-03): requested size, the
            // viewport and document extents it was derived from, and
            // the rendering generation.
            BrowserDebugLog.Log("surface", $"surface height {appliedSurfaceHeight:F0} -> {want:F0} dips reason={reason} viewport={viewport:F0} content={appliedContentHeight:F0} gen={view.CurrentGeneration}");
            appliedSurfaceHeight = want;
            Surface.HeightRequest = want;
            GpuView.HeightRequest = want;
            return true;
        }
        return false;
    }

    /// <summary>The horizontal mirror of ApplySurfaceHeight (Report 5,
    /// WS3): the surface stays viewport-wide (or document-wide when
    /// the document is narrower); the host grid carries the full
    /// scrollable width so the ScrollView gets a horizontal range.</summary>
    private bool ApplySurfaceWidth(string reason = "paint")
    {
        double viewport = Scroller.Width > 0 ? Scroller.Width : 800;
        double want = appliedContentWidth > 0 ? Math.Min(viewport, appliedContentWidth) : viewport;
        if (Math.Abs(want - appliedSurfaceWidth) > 1)
        {
            BrowserDebugLog.Log("surface", $"surface width {appliedSurfaceWidth:F0} -> {want:F0} dips reason={reason} viewport={viewport:F0} content={appliedContentWidth:F0} gen={view.CurrentGeneration}");
            appliedSurfaceWidth = want;
            Surface.WidthRequest = want;
            GpuView.WidthRequest = want;
            return true;
        }
        return false;
    }
    private bool autoLoaded;
    private bool paintFailed;
    /// <summary>Live animation-frame cadence: a ~60 Hz turn runs
    /// only while the view reports pending frame work, and stops
    /// on the first quiet turn (or while the window is inactive),
    /// so an idle page gains no wake beyond the 100 ms task timer
    /// that restarts the cadence when work appears.</summary>
    private bool frameTimerRunning;
    private bool windowActive = true;

    /// <summary>G1 GPU rung switch (the single switch in §12.3): when
    /// true the page paints into the SKGLView surface; any GPU failure
    /// clears it and the CPU SKCanvasView takes over.</summary>
    private bool useGpuSurface = true;

    /// <summary>Invalidates the visible rung's view (G1 GPU/CPU switch).</summary>
    private void InvalidatePage()
    {
        if (useGpuSurface) GpuView.InvalidateSurface();
        else Surface.InvalidateSurface();
    }
    private double lastPaintWidth, lastPaintHeight;
    private int lastAllocWidth, lastAllocHeight;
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
                "NctBrowser", "storage.json")),
            IdbDatabases = new Nct.Browser.Core.IndexedDb.IdbDatabaseManager(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "NctBrowser", "IndexedDB"))
        };
        view = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), appFetcher), pageCapabilities: pageCapabilities);
        // Live animation frames: the interactive shell drives the
        // view's frame pump (serve/headless/capture keep explicit
        // driving; see BrowserPageView.LiveFramePumpEnabled).
        view.LiveFramePumpEnabled = true;
        // Progressive presentation: the surface repaints when a page
        // publishes and again as its images arrive, rather than only
        // when the whole navigation task settles. The events fire on
        // pipeline/collector threads; marshal to the UI thread.
        view.PagePublished += () => MainThread.BeginInvokeOnMainThread(() => Surface.InvalidateSurface());
        view.ContentChanged += () => MainThread.BeginInvokeOnMainThread(() => Surface.InvalidateSurface());
        view.HistoryChanged += () => MainThread.BeginInvokeOnMainThread(UpdateHistoryUi);
        view.NavigationProgress += info => MainThread.BeginInvokeOnMainThread(() => OnNavigationProgress(info));
        // Owner-queue input (Report 7, WS2): both events are raised
        // on the document owner thread; everything they drive is
        // UI-affine, so they marshal here like the events above.
        view.LinkNavigationRequested += link => MainThread.BeginInvokeOnMainThread(() =>
        {
            if (Uri.TryCreate(link, UriKind.Absolute, out var queuedUri))
            {
                UrlEntry.Text = link;
                _ = NavigateToAsync(queuedUri);
            }
        });
        // Gate C (Report 9): the file-picker follow-up IS marshalled
        // now, through its own event - the owner records the intent
        // and returns; the picker is shown here, on the UI thread;
        // PickFileAsync posts the result back to the owner.
        view.FilePickerRequested += nodeId => MainThread.BeginInvokeOnMainThread(() =>
        {
            _ = PickFileAsync(nodeId);
        });
        view.QueuedInputProcessed += () => MainThread.BeginInvokeOnMainThread(() =>
        {
            // The reduced focus follow-up: the synchronous tap
            // handler's decisions, taken from the settled state the
            // owner produced.
            if (view.FocusedIsTextInput) ShowImeHostForFocused();
            else if (view.FocusedControlId is not null) { HideImeHost(); FocusCanvasForKeys(); }
            else HideImeHost();
            InvalidatePage();
        });
        var tap = new TapGestureRecognizer();
        tap.Tapped += OnSurfaceTapped;
        Surface.GestureRecognizers.Add(tap);
        // Pointer state feeds the dynamic pseudo-classes (:hover,
        // :active): the view hit-tests the position and re-runs the
        // cascade when the hovered or pressed element changes.
        var pointer = new PointerGestureRecognizer();
        pointer.PointerMoved += (_, e) => { if (e.GetPosition(Surface) is { } p && view.PointerMoved(p.X + Scroller.ScrollX, p.Y + Scroller.ScrollY)) InvalidatePage(); };
        pointer.PointerPressed += (_, e) => { if (e.GetPosition(Surface) is { } p && view.PointerPressed(p.X + Scroller.ScrollX, p.Y + Scroller.ScrollY)) InvalidatePage(); };
        pointer.PointerReleased += (_, _) => { if (view.PointerReleased()) InvalidatePage(); };
        pointer.PointerExited += (_, _) => { if (view.PointerExited()) InvalidatePage(); };
        Surface.GestureRecognizers.Add(pointer);
        DebugBridge.Current.View = view;
        DebugBridge.Current.Navigate = uri => NavigateToAsync(uri);
        DebugBridge.Current.SurfaceSize = () => (lastPaintWidth, lastPaintHeight);
        ImeEntry.TextChanged += OnImeHostTextChanged;
        ImeEditor.TextChanged += OnImeHostTextChanged;
        ImeEntry.Completed += (_, _) => { if (view.SendKey("Enter")) InvalidatePage(); };
        ImeEntry.Unfocused += (_, _) => HideImeHost();
        ImeEditor.Unfocused += (_, _) => HideImeHost();
        Scroller.Scrolled += (_, e) => { view.CompleteProvisionalForInput(); WheelTrace.Log($"scrolled y={e.ScrollY:F1} x={e.ScrollX:F1}"); HideImeHost(); Surface.TranslationY = e.ScrollY; Surface.TranslationX = e.ScrollX; GpuView.TranslationY = e.ScrollY; GpuView.TranslationX = e.ScrollX; view.SetScrollOffset(Scroller.ScrollX, e.ScrollY); InvalidatePage(); };
        Scroller.SizeChanged += (_, _) => { UpdateScrollBarVisibility(); if (ApplySurfaceHeight("scroller-resize") | ApplySurfaceWidth("scroller-resize")) InvalidatePage(); };
        AttachScrollInputCapture();
        AttachKeyboardCapture();
        BrowserDebugLog.Log("shell", "main page created; debug bridge registered");
        WheelTrace.Log("ui thread (main page ctor)");
    }

    private void AttachScrollInputCapture()
    {
        Scroller.HandlerChanged += (_, _) =>
        {
            if (Scroller.Handler?.PlatformView is not Microsoft.UI.Xaml.UIElement element) return;
            Microsoft.UI.Xaml.Input.PointerEventHandler pointer = (_, _) => CompleteBeforeScrollInput();
            Microsoft.UI.Xaml.Input.KeyEventHandler key = (_, _) => CompleteBeforeScrollInput();
            element.AddHandler(Microsoft.UI.Xaml.UIElement.PointerWheelChangedEvent, pointer, true);
            element.AddHandler(Microsoft.UI.Xaml.UIElement.PointerPressedEvent, pointer, true);
            element.AddHandler(Microsoft.UI.Xaml.UIElement.KeyDownEvent, key, true);
        };
    }

    private void CompleteBeforeScrollInput()
    {
        if (view.CompleteProvisionalForInput()) InvalidatePage();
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
        if (key is not null && view.SendKey(key)) { e.Handled = true; InvalidatePage(); }
    }

    private void OnNativeCharacterReceived(object sender, Microsoft.UI.Xaml.Input.CharacterReceivedRoutedEventArgs e)
    {
        var ch = e.Character;
        if (ch >= ' ' && ch != '' && view.InsertText(ch.ToString())) InvalidatePage();
    }

    private void FocusCanvasForKeys()
    {
        if (Surface.Handler?.PlatformView is Microsoft.UI.Xaml.UIElement element)
            element.Focus(Microsoft.UI.Xaml.FocusState.Programmatic);
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        // A hidden window gets no frames: minimize/deactivate stops
        // the frame cadence, activation lets the task timer restart
        // it when work is pending again.
        if (Window is not null)
        {
            Window.Deactivated += (_, _) => { windowActive = false; };
            Window.Activated += (_, _) => { windowActive = true; };
        }
        // Pump the page's script tasks (timers) while the shell is up; a
        // task that changed the document makes the next paint relayout.
        Dispatcher.StartTimer(TimeSpan.FromMilliseconds(100), () =>
        {
            try
            {
                if ((BrowserPageView.SnapshotPaintEnabled ? view.PumpScriptTasksNonBlocking() : view.PumpScriptTasks()) > 0) InvalidatePage();
                EnsureFrameTimer();
            }
            catch (Exception ex) { BrowserDebugLog.LogException("shell", ex); }
            return true;
        });
        // Starts the frame cadence when the view has pending frame
        // work and it is not already running; the cadence stops
        // itself on the first quiet or hidden turn.
        void EnsureFrameTimer()
        {
            if (frameTimerRunning || !windowActive || !view.HasPendingFrameWork) return;
            frameTimerRunning = true;
            Dispatcher.StartTimer(TimeSpan.FromMilliseconds(1000.0 / 60.0), () =>
            {
                try
                {
                    if (!windowActive || !view.HasPendingFrameWork) return false;
                    if (view.PumpAnimationFrame() > 0) InvalidatePage();
                    if (!view.HasPendingFrameWork) return false;
                    return true;
                }
                catch (Exception ex) { BrowserDebugLog.LogException("shell", ex); return false; }
                finally { if (!view.HasPendingFrameWork) frameTimerRunning = false; }
            });
        }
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
            _ = NavigateToAsync(uri);
        }
    }

    private void SetStatus(string text)
    {
        StatusLabel.Text = text;
        DebugBridge.Current.StatusText = text;
    }

    // ---- Navigation progress (responsiveness programme) ----
    // The progress row under the address bar is driven by the
    // view's NavigationProgress reports: the stage in flight, its
    // counted detail, and elapsed time from the navigation's own
    // clock. A 250 ms ticker keeps the elapsed reading current
    // while a stage runs long, and marks the stage stalled when
    // no report has arrived for five seconds — the honest state
    // for work that is still running but not reporting.

    private CancellationTokenSource? navigationCts;
    private string progressStage = "";
    private string progressDetail = "";
    private long progressElapsedMs;
    private DateTimeOffset progressLastReport = DateTimeOffset.MinValue;
    private bool progressActive;
    private int minimumProgressGeneration;

    private void BeginProgress()
    {
        minimumProgressGeneration = view.LatestNavigationGeneration + 1;
        progressActive = true;
        progressStage = "Connecting";
        progressDetail = "";
        progressElapsedMs = 0;
        progressLastReport = DateTimeOffset.Now;
        ProgressRow.IsVisible = true;
        ProgressSpinner.IsRunning = true;
        UpdateProgressLabel();
        Dispatcher.StartTimer(TimeSpan.FromMilliseconds(250), () =>
        {
            if (!progressActive) return false;
            UpdateProgressLabel();
            return true;
        });
    }

    private void OnNavigationProgress(NavigationProgressInfo info)
    {
        if (!progressActive || info.Generation < minimumProgressGeneration || info.Generation != view.LatestNavigationGeneration) return;
        progressStage = info.Stage;
        progressDetail = info.Detail;
        progressElapsedMs = info.ElapsedMs;
        progressLastReport = DateTimeOffset.Now;
        if (info.Stage == "Complete") { EndProgress(); return; }
        UpdateProgressLabel();
    }

    private void UpdateProgressLabel()
    {
        var seconds = progressElapsedMs / 1000.0 + (DateTimeOffset.Now - progressLastReport).TotalSeconds;
        var stalled = progressActive && (DateTimeOffset.Now - progressLastReport).TotalSeconds >= 5;
        var detail = string.IsNullOrEmpty(progressDetail) ? "" : $" — {progressDetail}";
        ProgressLabel.Text = stalled
            ? $"{progressStage}{detail} — still working ({seconds:F0}s, no recent progress report)"
            : $"{progressStage}{detail} ({seconds:F0}s)";
    }

    private void EndProgress()
    {
        progressActive = false;
        ProgressSpinner.IsRunning = false;
        ProgressRow.IsVisible = false;
    }

    private void OnStop(object? sender, EventArgs e)
    {
        // The escape path: cancelling the navigation token aborts
        // the in-flight fetch and every stage that observes it;
        // beginning a new navigation supersedes it the same way.
        // The displayed page is untouched either way.
        navigationCts?.Cancel();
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
        _ = NavigateToAsync(uri);
    }

    private void OnBack(object? sender, EventArgs e) => _ = TraverseAsync(-1);

    private void OnForward(object? sender, EventArgs e) => _ = TraverseAsync(1);

    private async Task TraverseAsync(int delta)
    {
        await view.TraverseHistoryAsync(delta);
        UpdateHistoryUi();
    }

    /// <summary>Reflects the view's session history: back/forward
    /// availability and the address bar (pushState changes the URL
    /// without a navigation, and the bar follows it).</summary>
    private void UpdateHistoryUi()
    {
        BackButton.IsEnabled = view.SessionHistoryIndex > 0;
        ForwardButton.IsEnabled = view.SessionHistoryIndex < view.SessionHistoryCount - 1;
        if (view.CurrentUri is { } uri && UrlEntry.Text != uri.ToString()) UrlEntry.Text = uri.ToString();
    }

    private void OnReload(object? sender, EventArgs e) => _ = ReloadAsync();

    private async Task ReloadAsync()
    {
        // The shell's reload: the same pipeline as a navigation, but
        // the view replaces the current history entry in place
        // instead of appending one.
        var label = view.CurrentUri?.ToString() ?? UrlEntry.Text?.Trim() ?? "";
        await RunPipelineAsync($"Reloading {label}…",
            (view, token) => view.ReloadAsync(token),
            finalUri: view.CurrentUri);
    }

    private async Task NavigateToAsync(Uri uri)
    {
        if (uri.IsFile && uri != LaunchOptions.Current.Url)
        {
            SetStatus($"Failed: Local files can only be opened when specified at launch.");
            return;
        }
        var file = uri.IsFile;
        await RunPipelineAsync($"Loading {uri}…",
            async (view, token) => file
                ? await view.LoadBytesAsync(await File.ReadAllBytesAsync(uri.LocalPath))
                : await view.NavigateAsync(uri, token),
            finalUri: file ? uri : null);
    }

    private async Task RunPipelineAsync(string status, Func<Rendering.BrowserPageView, CancellationToken, Task<IReadOnlyList<string>>> start, Uri? finalUri)
    {
        paintFailed = false;
        HideImeHost();
        SetStatus(status);
        navigationCts?.Cancel();
        using var cts = new CancellationTokenSource();
        navigationCts = cts;
        BeginProgress();
        try
        {
            // The pipeline runs OFF the UI thread: fetch, parse,
            // cascade, layout and script evaluation are CPU- and
            // I/O-heavy, and every continuation that resumed here
            // blocked window messages for their duration — the
            // "not responding" freeze on heavy pages. The view is
            // built for cross-thread use (its events marshal back
            // here; painting reads published snapshots), so the
            // shell's job is only to start the work and report it.
            var diagnostics = await Task.Run(async () => await start(view, cts.Token));
            if (!ReferenceEquals(navigationCts, cts)) return;
            var scriptDiagnostics = view.ScriptDiagnostics;
            var notes = diagnostics.Count + view.StyleDiagnostics.Count + view.ImageDiagnostics.Count + scriptDiagnostics.Count;
            SetStatus(notes > 0 ? $"{view.CurrentUri} — {notes} diagnostic(s)" : $"{view.CurrentUri}");
            if ((view.CurrentUri ?? finalUri) is { } shownUri)
                UrlEntry.Text = shownUri.ToString();
        }
        catch (OperationCanceledException)
        {
            if (!ReferenceEquals(navigationCts, cts)) return;
            SetStatus("Navigation stopped. The previous page is still shown.");
            BrowserDebugLog.Log("shell", "navigation cancelled by user or superseded");
        }
        catch (Exception ex)
        {
            if (!ReferenceEquals(navigationCts, cts)) return;
            SetStatus($"Failed: {ex.Message}");
            BrowserDebugLog.LogException("shell", ex);
        }
        finally
        {
            // Only the latest navigation owns the progress row: a
            // superseded navigation settling late must not hide the
            // row its replacement is reporting into.
            if (ReferenceEquals(navigationCts, cts)) { navigationCts = null; EndProgress(); }
        }
        UpdateHistoryUi();
        appliedContentHeight = -1;
        appliedSurfaceHeight = -1;
        appliedContentWidth = -1;
        appliedSurfaceWidth = -1;
        scrollBarLayoutSeen = null;
        // Invalidate FIRST and scroll unawaited: ScrollToAsync(0, 0) never
        // completes when the view is already at the origin (observed live —
        // the await parked here, the surface was never invalidated, and
        // navigated pages kept the previous paint / no paint at all).
        BrowserDebugLog.Log("shell", $"navigation settled; invalidating surface (hostHeightRequest={SurfaceHost.HeightRequest})");
        InvalidatePage();
        _ = Scroller.ScrollToAsync(0, 0, false);
    }

    private void OnPaintSurface(object? sender, SKPaintSurfaceEventArgs e)
    {
        WheelTrace.Log($"paintSurface enter scrollY={Scroller.ScrollY:F1} size={e.Info.Width}x{e.Info.Height}");
        if (paintFailed) { e.Surface.Canvas.Clear(SkiaSharp.SKColors.White); return; }
        try
        {
            lastPaintWidth = e.Info.Width;
            lastPaintHeight = e.Info.Height;
            if (e.Info.Width != lastAllocWidth || e.Info.Height != lastAllocHeight)
            {
                BrowserDebugLog.Log("surface", $"allocated {e.Info.Width}x{e.Info.Height}px (was {lastAllocWidth}x{lastAllocHeight}) requested {Surface.Width:F0}x{Surface.Height:F0} dips gen={view.CurrentGeneration} scrollY={Scroller.ScrollY:F1}");
                lastAllocWidth = e.Info.Width; lastAllocHeight = e.Info.Height;
            }
            var clipBounds = e.Surface.Canvas.DeviceClipBounds;
            var paintWatch = System.Diagnostics.Stopwatch.StartNew();
            // The surface is viewport-sized and stuck to the visible band
            // (see the Scrolled handler): paint document coordinates by
            // translating the canvas, and let the painter cull everything
            // outside the band.
            float scrollYPx = (float)(Scroller.ScrollY * Density);
            float scrollXPx = (float)(Scroller.ScrollX * Density);
            e.Surface.Canvas.Translate(-scrollXPx, -scrollYPx);
            var visibleRect = new SkiaSharp.SKRect(scrollXPx, scrollYPx, scrollXPx + e.Info.Width, scrollYPx + e.Info.Height);
            view.Paint(e.Surface.Canvas, e.Info.Width, visibleRect);
            paintWatch.Stop();
            if (paintWatch.ElapsedMilliseconds >= 16)
                BrowserDebugLog.Log("paint", $"paint took {paintWatch.ElapsedMilliseconds}ms surface {e.Info.Width}x{e.Info.Height} clip {clipBounds.Left:F0},{clipBounds.Top:F0}-{clipBounds.Right:F0},{clipBounds.Bottom:F0}");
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
                    BrowserDebugLog.Log("surface", $"host height {appliedContentHeight:F0} -> {heightDips:F0} dips reason=content gen={view.CurrentGeneration} viewport={Scroller.Height:F0}");
                    appliedContentHeight = heightDips;
                    SurfaceHost.HeightRequest = heightDips;
                    ApplySurfaceHeight("content-height");
                }
                // Horizontal mirror (Report 5, WS3): the host carries
                // the scrollable-overflow width; the surface itself
                // stays viewport-wide and sticks via TranslationX.
                var widthDips = layout.ScrollableOverflow.Width > 0
                    ? Math.Ceiling(layout.ScrollableOverflow.Width / Density)
                    : Math.Ceiling(Scroller.Width);
                if (Math.Abs(widthDips - appliedContentWidth) > 1)
                {
                    BrowserDebugLog.Log("surface", $"host width {appliedContentWidth:F0} -> {widthDips:F0} dips reason=content gen={view.CurrentGeneration} viewport={Scroller.Width:F0}");
                    appliedContentWidth = widthDips;
                    SurfaceHost.WidthRequest = widthDips;
                    ApplySurfaceWidth("content-width");
                }
                UpdateScrollBarVisibility();
            }
            else BrowserDebugLog.Log("paint", $"surface {e.Info.Width}x{e.Info.Height} — no layout yet");
            WheelTrace.Log("paintSurface exit");
        }
        catch (Exception ex)
        {
            paintFailed = true;
            BrowserDebugLog.LogException("paint", ex);
            SetStatus($"Page rendering stopped: {ex.Message}. Navigate or reload to retry.");
        }
    }

    /// <summary>G1 GPU paint path: wraps the SKGLView surface (the view
    /// owns the GRContext) and paints the same page through the
    /// surface abstraction. Any failure disables the rung and falls
    /// back to CPU without losing the page.</summary>
    private void OnPaintGLSurface(object? sender, SKPaintGLSurfaceEventArgs e)
    {
        if (!useGpuSurface) return;
        try
        {
            WheelTrace.Log($"paintGLSurface enter scrollY={Scroller.ScrollY:F1} size={e.Info.Width}x{e.Info.Height}");
            var gpu = GpuSurface.Wrap(e.Surface);
            try
            {
                float scrollYPx = (float)(Scroller.ScrollY * Density);
                float scrollXPx = (float)(Scroller.ScrollX * Density);
                gpu.Canvas.Translate(-scrollXPx, -scrollYPx);
                var visibleRect = new SkiaSharp.SKRect(scrollXPx, scrollYPx, scrollXPx + e.Info.Width, scrollYPx + e.Info.Height);
                view.Paint(gpu, e.Info.Width, visibleRect);
            }
            finally { gpu.Dispose(); }
        }
        catch (Exception ex)
        {
            BrowserDebugLog.LogException("paint-gpu", ex);
            FallBackToCpu("paint exception: " + ex.Message);
        }
    }

    /// <summary>Disables the GPU rung and shows the CPU surface (G1
    /// device-loss / failure path). Idempotent; safe from any thread
    /// through the main thread hop.</summary>
    private void FallBackToCpu(string reason)
    {
        if (!useGpuSurface) return;
        useGpuSurface = false;
        BrowserDebugLog.Log("surface", $"GPU rung disabled, CPU fallback ({reason})");
        MainThread.BeginInvokeOnMainThread(() =>
        {
            GpuView.IsVisible = false;
            Surface.IsVisible = true;
            InvalidatePage();
        });
    }

    private void OnSurfaceTapped(object? sender, TappedEventArgs e)
    {
        var position = e.GetPosition(Surface);
        if (position is null) return;
        double x = (position.Value.X + Scroller.ScrollX) * Density, y = (position.Value.Y + Scroller.ScrollY) * Density;
        bool clickPrevented = view.DispatchClick(x, y);
        if (view.DispatchClickWasQueued)
        {
            // Owner-queue input (Report 7, WS2): the click was
            // posted to the document's owner and has not been
            // processed yet. Its outcomes (focus, IME host, link
            // navigation) arrive through the view's events; deciding
            // anything here from pre-dispatch state would act on a
            // click the page has not seen - including navigating a
            // link the page would have prevented.
            InvalidatePage();
            return;
        }
        if (clickPrevented)
        {
            InvalidatePage();
            return; // a listener prevented the default action
        }
        if (view.FocusedControlId is { } focusedId
            && view.GetControls().FirstOrDefault(c => c.NodeId == focusedId) is { Kind: "File" })
        {
            // A file control's activation is the platform picker; the
            // host holds the chosen name only, never the contents.
            _ = PickFileAsync(focusedId);
            InvalidatePage();
            return;
        }
        if (view.FocusedIsTextInput)
        {
            // A text control has the page's focus: the native edit
            // host takes the keyboard (and the IME) over it.
            ShowImeHostForFocused();
            InvalidatePage();
            return;
        }
        if (view.FocusedControlId is not null)
        {
            // The tap landed on a control: it has the page's focus, so
            // give the canvas the keyboard.
            HideImeHost();
            FocusCanvasForKeys();
            InvalidatePage();
            return;
        }
        HideImeHost();
        if (view.HitTestLink(x, y) is { } link && Uri.TryCreate(link, UriKind.Absolute, out var uri))
        {
            UrlEntry.Text = link;
            _ = NavigateToAsync(uri);
        }
        else InvalidatePage();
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
        if (view.SyncTextFromHost(id, text, caret)) InvalidatePage();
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
            // Gate C: in owner-input mode this posts the result to
            // the document's owner (its input/change events run
            // there); outside it, it is the direct SetControlFile
            // call this always was.
            if (view.SetControlFileFromPicker(nodeId, picked.FileName, bytes, MediaTypeFor(picked.FileName)))
                InvalidatePage();
        }
        catch (Exception ex)
        {
            BrowserDebugLog.LogException("filepicker", ex);
        }
    }
}
