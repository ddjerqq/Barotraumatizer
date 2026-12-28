using System.ComponentModel;
using Microsoft.Extensions.Logging;

namespace SimpleAgent;

internal sealed class AgentTools(StatusApiClient apiClient, ILogger<AgentTools> logger)
{
    [Description("Gets the current UTC date and time in ISO-8601 format.")]
    public static string GetCurrentTime() => DateTimeOffset.UtcNow.ToString("O");

    [Description("Fetches a JSON status payload from an HTTP/HTTPS endpoint.")]
    public async Task<string> FetchServiceStatusAsync(
        [Description("Full URL to query")] string url,
        CancellationToken ct)
    {
        logger.LogInformation("Fetching status from {Url}", url);
        return await apiClient.GetStatusJsonAsync(url, ct);
    }
}