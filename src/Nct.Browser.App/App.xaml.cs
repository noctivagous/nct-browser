namespace Nct.Browser.App;

public partial class App : Application
{
    public App()
    {
        InitializeComponent();
    }

    protected override Window CreateWindow(IActivationState? activationState) =>
        new Window(new MainPage()) { Title = "NCT Browser", Width = 1100, Height = 800 };
}
