namespace Nct.Browser.Rendering;

/// <summary>Capabilities that future page-facing host operations must request.
/// These names describe a boundary, not implemented web permissions.</summary>
public enum PageCapability { Network, Storage, FileSystem, Clipboard, Debug, Shell }

/// <summary>
/// Immutable host grants for a page. An absent grant is denied. A grant alone
/// never replaces origin, permission, secure-context or resource policy.
/// Enforcement today: the view checks Network for page subresources, form
/// submissions and fetch(); the debug server enforces its own token policy.
/// Top-level navigation is host-initiated and is not capability-gated.
/// </summary>
public sealed class PageCapabilities
{
    private readonly HashSet<PageCapability> grants;
    public static PageCapabilities None { get; } = new();

    public PageCapabilities(IEnumerable<PageCapability>? grants = null)
        => this.grants = grants is null ? [] : new HashSet<PageCapability>(grants);

    public bool Allows(PageCapability capability) => grants.Contains(capability);
}
