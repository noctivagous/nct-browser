using System.Net;
using Nct.Browser.Core.Network;

namespace Nct.Browser.Rendering;

/// <summary>The private-network gate from
/// docs/private-network-access-plan.md, implemented for the checked
/// transport (subresources, script fetch, form submissions — every
/// page-initiated request that already runs the per-hop policy
/// check). The rule, keyed on address classes of the RESOLVED
/// addresses (see AddressClassifier):
///
///   public page → local/private target: DENY, for every gated
///     request type, before the request is sent, per redirect hop.
///   private/loopback page → any target: ALLOW (a home-lab page
///     talking to its own network is the legitimate use).
///   page with no establishable origin: treated as public (fail
///     closed — its requests get no private access).
///
/// Top-level navigation: USER-initiated navigation is NOT gated —
/// it rides the navigation transport, and the plan exempts
/// user-typed navigation. SCRIPT-initiated navigation (the
/// location bridge) is gated since the P1 slice: it runs the one
/// navigation pipeline over the checked transport, with this gate
/// keyed on the navigating page and the navigation policy check
/// (PageNetworkPolicy.CheckNavigation — capability and scheme, no
/// mixed-content rule), so a public page's script cannot navigate
/// the browser to a non-public target.
///
/// The gate is a delegate for PageFetcher.BeginAddressGate: it
/// resolves the target host once, classifies the answer set (any
/// private address in a mixed set makes the target private), and
/// returns the vetted addresses, which the transport pins for the
/// connection — the checked set is the connected set, so a
/// rebinding second answer never reaches the socket.
///
/// The development override NCT_ALLOW_PRIVATE_NETWORK=1 disables
/// the DENIAL only (resolution and pinning stay): read once, and
/// the shell logs when it is active. It exists for the loopback
/// test rig; it is not a per-site permission.</summary>
public static class PrivateNetworkGate
{
    private static readonly Lazy<bool> OverrideFromEnvironment = new(
        () => Environment.GetEnvironmentVariable("NCT_ALLOW_PRIVATE_NETWORK") == "1");

    /// <summary>True when the session override disables the denial.
    /// The shell surfaces this in the debug log at startup; it must
    /// never be silent.</summary>
    public static bool OverrideActive => OverrideFromEnvironment.Value;

    /// <summary>Builds the gate for one page. The page's own address
    /// class is resolved once per gate (per operation) and cached
    /// in the closure; each target hop is resolved fresh. A custom
    /// resolver and an explicit override replace the environment
    /// defaults in tests.</summary>
    public static Func<Uri, CancellationToken, Task<IPAddress[]>> ForPage(
        Uri? pageUri,
        Func<string, CancellationToken, Task<IPAddress[]>>? resolver = null,
        bool? allowPrivateOverride = null)
    {
        resolver ??= HostAddressResolver.ResolveAsync;
        var allow = allowPrivateOverride ?? OverrideActive;
        Task<NetworkAddressClass>? pageClass = null;
        return async (target, cancellationToken) =>
        {
            var targetAddresses = await resolver(target.Host, cancellationToken);
            var targetClass = AddressClassifier.ClassifySet(targetAddresses);
            if (targetClass is null)
                throw new UnauthorizedAccessException($"Private-network gate: '{target.Host}' resolved to no addresses.");
            if (!allow && targetClass.Value != NetworkAddressClass.Public)
            {
                pageClass ??= ClassifyPageAsync();
                if (await pageClass == NetworkAddressClass.Public)
                    throw new UnauthorizedAccessException(
                        $"Private-network gate: a public page may not request a {targetClass.Value} target ({target}).");
            }
            return targetAddresses;

            async Task<NetworkAddressClass> ClassifyPageAsync()
            {
                if (PageOrigin.Of(pageUri) is not { } origin) return NetworkAddressClass.Public;
                try
                {
                    var addresses = await resolver(origin.Host, cancellationToken);
                    return AddressClassifier.ClassifySet(addresses) ?? NetworkAddressClass.Public;
                }
                catch { return NetworkAddressClass.Public; }
            }
        };
    }
}
