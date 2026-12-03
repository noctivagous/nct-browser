namespace Nct.Browser.Core.Network;

/// <summary>The URL Standard's host-to-ASCII step shared by the page
/// origin (PageOrigin) and the script URL model (UrlState): a Unicode
/// host maps through IDN to punycode so a Unicode name and its
/// punycode form are one host, and ASCII case folds. An unmappable
/// name fails. Percent-encoded hosts are rejected by the URI parser
/// before this step (a recorded fail-closed divergence); the IPv4
/// canonicalization lives in WebIpv4Parser.</summary>
public static class HostCanonicalization
{
    public static bool TryToAscii(string host, out string ascii)
    {
        ascii = host;
        if (host.Any(c => c > 127))
        {
            try { ascii = new System.Globalization.IdnMapping().GetAscii(host); }
            catch (ArgumentException) { ascii = ""; return false; }
        }
        ascii = ascii.ToLowerInvariant();
        return true;
    }
}
