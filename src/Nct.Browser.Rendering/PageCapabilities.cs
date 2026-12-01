namespace Nct.Browser.Rendering;

/// <summary>Capabilities that future page-facing host operations must request.
/// These names describe a boundary, not implemented web permissions.</summary>
public enum PageCapability { Network, Storage, FileSystem, Clipboard, Debug, Shell }

/// <summary>
/// Immutable host grants for a page. An absent grant is denied. A grant alone
/// never replaces origin, permission, secure-context or resource policy.
/// Existing resource and debug paths do not yet enforce this contract.
/// </summary>
public sealed class PageCapabilities
{
    private readonly HashSet<PageCapability> grants;
    public static PageCapabilities None { get; } = new();

    public PageCapabilities(IEnumerable<PageCapability>? grants = null)
        => this.grants = grants is null ? [] : new HashSet<PageCapability>(grants);

    public bool Allows(PageCapability capability) => grants.Contains(capability);
}
