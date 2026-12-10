namespace Nct.Browser.App.Shell;

/// <summary>Bounds modes for Secondary Layer elements (§2.6).</summary>
internal enum SecondaryBoundsMode
{
    /// <summary>Positioned against the window/viewport, not the page. The only mode the host shows today.</summary>
    ViewportBound,
    /// <summary>On top of the page; follows the viewport, not page scroll. Registrable, not shown yet.</summary>
    PageOverlay,
    /// <summary>Inside the page's layout/scroll context. Registrable, not shown yet.</summary>
    PageIntegrated,
}

internal sealed record SecondaryElement(string Name, SecondaryBoundsMode Mode, Func<object> Create);

/// <summary>Registry for Secondary Layer elements: name, bounds mode,
/// and factory. Modes (b) and (c) can be registered now; the host
/// only displays (a) until their surfaces are built.</summary>
internal sealed class SecondaryLayerRegistry
{
    private readonly Dictionary<string, SecondaryElement> elements = new(StringComparer.Ordinal);

    public void Register(string name, SecondaryBoundsMode mode, Func<object> create)
    {
        ArgumentNullException.ThrowIfNull(create);
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Elements need a name.", nameof(name));
        elements[name] = new SecondaryElement(name, mode, create);
    }

    public SecondaryElement Get(string name) => elements.TryGetValue(name, out var element)
        ? element
        : throw new ArgumentException($"No Secondary Layer element named '{name}'.", nameof(name));

    public IReadOnlyList<SecondaryElement> List() => elements.Values
        .OrderBy(element => element.Name, StringComparer.Ordinal).ToArray();
}

/// <summary>Names of elements the shell registers on first use.</summary>
internal static class SecondaryLayerElements
{
    public const string Settings = "Settings";
}
