namespace Nct.Browser.App.Shell;

/// <summary>The Secondary Layer host: an overlay container above the
/// page view. Viewport-Bound elements (Settings) render here;
/// other modes report that their surface is not built yet instead
/// of rendering wrongly.</summary>
internal sealed class SecondaryLayerHost(Grid container)
{
    private string? shown;

    public string? Shown => shown;
    public bool IsShowing => shown is not null;

    public void Show(SecondaryElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        if (element.Mode != SecondaryBoundsMode.ViewportBound)
            throw new InvalidOperationException($"Secondary Layer cannot show '{element.Name}': {element.Mode} has no surface yet.");
        container.Children.Clear();
        if (element.Create() is not View view)
            throw new InvalidOperationException($"Secondary Layer element '{element.Name}' did not produce a view.");
        view.HorizontalOptions = LayoutOptions.Fill;
        view.VerticalOptions = LayoutOptions.Fill;
        container.Children.Add(view);
        container.IsVisible = true;
        shown = element.Name;
    }

    public void Hide()
    {
        container.Children.Clear();
        container.IsVisible = false;
        shown = null;
    }
}
