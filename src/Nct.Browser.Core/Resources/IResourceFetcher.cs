namespace Nct.Browser.Core.Resources;

/// <summary>
/// Host resource transport returning buffered bytes and response metadata.
/// Cancellation is passed through to the operation. This contract does not
/// implement Fetch, origin checks, credentials policy, or streaming.
/// </summary>
public interface IResourceFetcher
{
    Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default);
    Task<FetchedPage> FetchAsync(Uri uri, string method, byte[]? body, string? contentType, CancellationToken cancellationToken = default);
    /// <summary>GET with policy checked before every request, including redirects. Implementations must not auto-follow redirects outside this check.</summary>
    Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default)
        => Task.FromException<FetchedPage>(new NotSupportedException("This transport cannot enforce redirect policy."));
    /// <summary>Checked request; redirect handling must validate each target before sending it.</summary>
    Task<FetchedPage> FetchCheckedAsync(Uri uri, string method, byte[]? body, string? contentType, Action<Uri> check, CancellationToken cancellationToken = default)
        => Task.FromException<FetchedPage>(new NotSupportedException("This transport cannot enforce redirect policy."));
}
