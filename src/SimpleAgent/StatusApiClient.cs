namespace SimpleAgent;

internal sealed class StatusApiClient(HttpClient httpClient)
{
    public async Task<string> GetStatusJsonAsync(string url, CancellationToken ct) =>
        await httpClient.GetStringAsync(url, ct);
}