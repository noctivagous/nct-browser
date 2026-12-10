namespace Nct.Browser.App.Shell;

/// <summary>Conversion between screen DIPs and renderer coordinates for a tab.</summary>
internal static class ZoomGeometry
{
    private static readonly double[] Levels = [0.25, 0.33, 0.5, 0.67, 0.75, 0.8, 0.9, 1, 1.1, 1.25, 1.5, 1.75, 2, 2.5, 3, 4, 5];
    public static bool Valid(double zoom) => double.IsFinite(zoom) && zoom is >= 0.25 and <= 5;
    public static double ToLayout(double dips, double density, double zoom) => dips * density / zoom;
    public static double ToDips(double layout, double density, double zoom) => layout * zoom / density;
    public static double Step(double zoom, int direction) => direction > 0
        ? Levels.FirstOrDefault(level => level > zoom + 0.0001, Levels[^1])
        : Levels.LastOrDefault(level => level < zoom - 0.0001, Levels[0]);
}
