using Nct.Browser.Core.Debug;

namespace Nct.Browser.App;

public partial class App : Application
{
    public App()
    {
        InitializeComponent();
        BrowserDebugLog.Log("app", $"NCT Browser starting; log at {BrowserDebugLog.FilePath}");
        DebugServer.Start();
    }

    /// <summary>Second-shell selection (A7 seam): the default shell
    /// stays exactly as it was; --shell skin (or NCT_SHELL=skin via
    /// LaunchOptions) hosts ShellPage, which binds the same stores
    /// over the same view-hosting model.</summary>
    protected override Window CreateWindow(IActivationState? activationState)
    {
        if (string.Equals(LaunchOptions.Current.Shell, "skin", StringComparison.OrdinalIgnoreCase))
        {
            var skinWindow = new Window(new Shell.ShellPage()) { Title = "NCT Browser", Width = 1280, Height = 800 };
            // The NCT winbar replaces the OS caption: the flag is
            // (re)asserted when the window activates and on every
            // WinBar layout, because the platform can reset it
            // around activation (skin host only).
            skinWindow.Activated += (_, _) =>
            {
                try { if (skinWindow.Page is Shell.ShellPage shell) shell.ReassertTitleBar(); }
                catch (Exception ex) { BrowserDebugLog.LogException("skin", ex); }
            };
            return skinWindow;
        }
        return new Window(new MainPage()) { Title = "NCT Browser", Width = 1100, Height = 800 };
    }
}
