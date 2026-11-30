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

    protected override Window CreateWindow(IActivationState? activationState) =>
        new Window(new MainPage()) { Title = "NCT Browser", Width = 1100, Height = 800 };
}
