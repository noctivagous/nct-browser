using System.Net;
using System.Net.Sockets;

namespace Nct.Browser.Core.Network;

/// <summary>How public an address is, ordered by privateness: a
/// higher value is a more private address. The private-network
/// policy (docs/private-network-access-plan.md) is expressed in
/// these classes: a target is local/private when ANY address its
/// name resolves to falls in a non-public class.</summary>
public enum NetworkAddressClass
{
    Public = 0,
    Private = 1,
    LinkLocal = 2,
    Loopback = 3,
    ThisNetwork = 4,
}

/// <summary>Classifies a single resolved address. Classification is
/// by ADDRESS, never by name or URL text. IPv4-mapped IPv6 addresses
/// classify as the IPv4 address they map. The class sets are exactly
/// the plan's: loopback 127/8 and ::1; private 10/8, 172.16/12,
/// 192.168/16 and fc00::/7; link-local 169.254/16 (cloud metadata
/// lives there) and fe80::/10; this-network 0/8 and ::. Shared
/// address space (100.64/10) is deliberately NOT classified private
/// here — the plan's list does not include it; see the standards
/// backlog for the open question.</summary>
public static class AddressClassifier
{
    public static NetworkAddressClass Classify(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = address.GetAddressBytes();
            if (b[0] == 127) return NetworkAddressClass.Loopback;
            if (b[0] == 10) return NetworkAddressClass.Private;
            if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return NetworkAddressClass.Private;
            if (b[0] == 192 && b[1] == 168) return NetworkAddressClass.Private;
            if (b[0] == 169 && b[1] == 254) return NetworkAddressClass.LinkLocal;
            if (b[0] == 0) return NetworkAddressClass.ThisNetwork;
            return NetworkAddressClass.Public;
        }
        if (address.Equals(IPAddress.IPv6Loopback)) return NetworkAddressClass.Loopback;
        if (address.Equals(IPAddress.IPv6Any)) return NetworkAddressClass.ThisNetwork;
        var v6 = address.GetAddressBytes();
        if ((v6[0] & 0xfe) == 0xfc) return NetworkAddressClass.Private;          // fc00::/7
        if (v6[0] == 0xfe && (v6[1] & 0xc0) == 0x80) return NetworkAddressClass.LinkLocal; // fe80::/10
        return NetworkAddressClass.Public;
    }

    /// <summary>The class of a resolved address SET: the most
    /// private class present (fail closed on mixed answers — a name
    /// resolving to both a public and a private address is treated
    /// as private). An empty set has no class and returns null;
    /// callers fail closed for it.</summary>
    public static NetworkAddressClass? ClassifySet(IEnumerable<IPAddress> addresses)
    {
        NetworkAddressClass? result = null;
        foreach (var address in addresses)
        {
            var cls = Classify(address);
            if (result is null || cls > result.Value) result = cls;
        }
        return result;
    }
}

/// <summary>Resolves a host name or literal to its address set, the
/// one resolution the private-network gate checks and the checked
/// transport then connects to (no second resolution at connect
/// time, so there is no rebinding window). Literal addresses —
/// including the WHATWG IPv4 forms (0x7f.1, 2130706433, 0177.0.0.1),
/// which the OS resolver and IPAddress do not reliably parse —
/// are recognised by WebIpv4Parser before DNS is consulted. A host
/// that LOOKS like an IPv4 form but fails the parser is invalid,
/// not a DNS name (the URL Standard's ends-in-a-number rule), and
/// resolution fails closed for it.</summary>
public static class HostAddressResolver
{
    public static async Task<IPAddress[]> ResolveAsync(string host, CancellationToken cancellationToken = default)
    {
        if (host.StartsWith('[') && host.EndsWith(']')) host = host[1..^1];
        if (IPAddress.TryParse(host, out var literal)) return [literal];
        if (WebIpv4Parser.LooksLikeIpv4(host))
        {
            if (WebIpv4Parser.TryParse(host, out var ipv4)) return [ipv4];
            throw new UriFormatException($"The host '{host}' looks like an IPv4 address but is not a valid one.");
        }
        return await Dns.GetHostAddressesAsync(host, cancellationToken);
    }
}
