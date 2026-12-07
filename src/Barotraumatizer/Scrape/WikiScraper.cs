namespace Barotraumatizer.Scrape;

public sealed class WikiScraper(HttpClient http) : IDisposable
{
    private readonly string _cfClearance = "CF__CLEARANCE".FromEnvRequired();
    private readonly string _userAgent = "SCRAPER__USER_AGENT".FromEnvRequired();

    public async Task<string> FetchContentFor(string url, CancellationToken ct = default)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"{url}?action=raw");
        request.Headers.Add("user-agent", _userAgent);
        request.Headers.Add("cookie", $"cf_clearance={_cfClearance}");
        var result = await http.SendAsync(request, ct);
        
        switch (result.StatusCode)
        {
            case System.Net.HttpStatusCode.Forbidden:
                throw new InvalidOperationException("403: Forbidden. Refresh CF__CLEARANCE.");
            case System.Net.HttpStatusCode.NotFound:
                throw new InvalidOperationException($"404: Not Found. Check the URL. ({url})");
            default:
                result.EnsureSuccessStatusCode();
                return await result.Content.ReadAsStringAsync(ct);
        }
    }

    public void Dispose()
    {
        http.Dispose();
    }
}