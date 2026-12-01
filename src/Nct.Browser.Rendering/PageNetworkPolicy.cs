namespace Nct.Browser.Rendering;

/// <summary>The per-request gate for page-initiated network access,
/// enforced by the checked transport (PageFetcher.FetchCheckedAsync)
/// before every request, including each redirect hop: the view must
/// hold the Network capability, the target must be http or https,
/// and an HTTPS page may not request an HTTP target. The grant is a
/// capability switch, not a security boundary. It composes with the
/// script-fetch origin/CORS rules (PageOrigin, CorsPolicy) and the
/// private-network address gate (PrivateNetworkGate), which the
/// transport enforces alongside this check (see
/// docs/page-network-access.md).</summary>
internal static class PageNetworkPolicy
{
    public static void Check(PageContext context, Uri target)
    {
        context.Token.ThrowIfCancellationRequested();
        if (!context.Capabilities.Allows(PageCapability.Network))
            throw new UnauthorizedAccessException("Page network capability is unavailable.");
        if (!target.IsAbsoluteUri || (target.Scheme != Uri.UriSchemeHttp && target.Scheme != Uri.UriSchemeHttps))
            throw new UnauthorizedAccessException("Page network requests require HTTP or HTTPS.");
        if (context.Uri?.Scheme == Uri.UriSchemeHttps && target.Scheme == Uri.UriSchemeHttp)
            throw new UnauthorizedAccessException("Insecure page network request blocked.");
    }
}
