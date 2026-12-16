using SkiaSharp.Views.Maui.Controls.Hosting;

namespace Nct.Browser.App;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<App>().UseSkiaSharp();
        // The skin shell's bundled typefaces register only when the
        // skin host is selected (LaunchOptions already parsed in
        // Program.Main): the default shell never initializes them.
        if (string.Equals(LaunchOptions.Current.Shell, "skin", StringComparison.OrdinalIgnoreCase))
        {
            builder.ConfigureFonts(fonts =>
            {
                fonts.AddFont("SpaceGrotesk-Variable.ttf", "SpaceGrotesk");
                fonts.AddFont("Inter-Variable.ttf", "Inter");
                fonts.AddFont("JetBrainsMono-Variable.ttf", "JetBrainsMono");
                fonts.AddFont("JetBrainsMono-Italic-Variable.ttf", "JetBrainsMonoItalic");
            });
        }
        return builder.Build();
    }
}
