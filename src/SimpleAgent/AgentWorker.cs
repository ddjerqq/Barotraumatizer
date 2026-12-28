using System.Threading.Channels;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace SimpleAgent;

internal sealed class AgentWorker(
    IServiceScopeFactory scopeFactory,
    Channel<string> channel,
    ILogger<AgentWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await foreach (var message in channel.Reader.ReadAllAsync(ct))
        {
            await ProcessMessageAsync(message, ct);
        }
    }

    private async Task ProcessMessageAsync(string message, CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();

        var client = scope.ServiceProvider.GetRequiredService<IChatClient>();
        var tools = scope.ServiceProvider.GetRequiredService<AgentTools>();

        var options = new ChatOptions
        {
            Tools =
            [
                AIFunctionFactory.Create(AgentTools.GetCurrentTime),
                AIFunctionFactory.Create(tools.FetchServiceStatusAsync),
            ]
        };

        List<ChatMessage> history =
        [
            new(ChatRole.System, "You are a concise assistant. Use tools whenever factual or live-status help is needed."),
            new(ChatRole.User, message),
        ];

        var response = await client.GetResponseAsync(history, options, ct);
        logger.LogInformation("Agent: {Reply}", response.Text);
    }
}