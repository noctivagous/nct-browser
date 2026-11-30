namespace Nct.Browser.Core;

public sealed record FetchedPage(Uri FinalUri, int StatusCode, string? ContentType, string? CharacterSet, byte[] Bytes);

/// <summary>Fetches pages as raw bytes. Decoding is the parser's job; the fetcher never interprets the body.</summary>
public class PageFetcher
{
    private static readonly HttpClient Shared = CreateClient();
    private readonly HttpClient client;
    public PageFetcher() : this(Shared) { }
    public PageFetcher(HttpClient client) => this.client = client;
    private static HttpClient CreateClient()
    {
        var client = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = System.Net.DecompressionMethods.All });
        client.DefaultRequestHeaders.UserAgent.ParseAdd("NctBrowser/0.1");
        return client;
    }
    public virtual async Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(uri);
        using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseContentRead, cancellationToken);
        var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        return new(response.RequestMessage?.RequestUri ?? uri, (int)response.StatusCode, response.Content.Headers.ContentType?.MediaType, response.Content.Headers.ContentType?.CharSet, bytes);
    }
}
