namespace Nct.Browser.Rendering;

/// <summary>Initial request restrictions; redirect and address policy remain separate work.</summary>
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
