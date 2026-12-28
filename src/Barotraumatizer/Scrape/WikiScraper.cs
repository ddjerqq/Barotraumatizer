using System.Net;
using Common;

namespace Barotraumatizer.Scrape;

public sealed class WikiScraper(HttpClient http) : IDisposable
{
    private readonly string _cfClearance = "CF__CLEARANCE".FromEnvRequired();
    private readonly string _userAgent = "SCRAPER__USER_AGENT".FromEnvRequired();

    /// <summary>
    /// Fetches the raw content of a MediaWiki page by appending `?action=raw` to the URL.
    /// This method handles HTTP status codes and throws exceptions for unexpected responses.
    /// </summary>
    /// <param name="url">The url of the article</param>
    /// <param name="ct">The cancellation token</param>
    /// <returns>The raw content, if found, null otherwise</returns>
    /// <exception cref="HttpRequestException">When getting 403, or an unknown response.StatusCode</exception>
    public async Task<string?> FetchContentFor(string url, CancellationToken ct = default)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"{url}?action=raw");
        request.Headers.Add("user-agent", _userAgent);
        request.Headers.Add("cookie", $"cf_clearance={_cfClearance}");
        var result = await http.SendAsync(request, ct);

        switch (result.StatusCode)
        {
            case HttpStatusCode.OK:
                return await result.Content.ReadAsStringAsync(ct);
            case HttpStatusCode.NotFound:
                return null;
            case HttpStatusCode.Forbidden:
                throw new HttpRequestException("Refresh CF__CLEARANCE.", inner: null, statusCode: HttpStatusCode.Forbidden);
            default:
                throw new HttpRequestException($"Unexpected status code {result.StatusCode} for {url}", inner: null, statusCode: result.StatusCode);
        }
    }

    public void Dispose()
    {
        http.Dispose();
    }
}