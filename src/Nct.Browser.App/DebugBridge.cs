using Nct.Browser.Rendering;

namespace Nct.Browser.App;

/// <summary>
/// The live wires between the shell and the debug system (the debug window and
/// the debug HTTP server). MainPage registers itself here when created; both
/// debug faces read the SAME live BrowserPageView the user is looking at, so
/// what they report is the actual open app's state, never a re-run.
/// </summary>
public sealed class DebugBridge
{
    public static DebugBridge Current { get; } = new();

    /// <summary>The live page view behind the visible canvas.</summary>
    public BrowserPageView? View { get; set; }

    /// <summary>Navigates the shell (push history), as the Go button does.</summary>
    public Func<Uri, Task>? Navigate { get; set; }

    /// <summary>The shell's current status line text.</summary>
    public string StatusText { get; set; } = "";

    /// <summary>The paint surface's current size in device pixels, when known.</summary>
    public Func<(double Width, double Height)>? SurfaceSize { get; set; }

    /// <summary>The open debug window, if any (single instance).</summary>
    public Window? DebugWindow { get; set; }
}
