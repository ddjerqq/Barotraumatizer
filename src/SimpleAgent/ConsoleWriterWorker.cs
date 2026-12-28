using System.Threading.Channels;
using Microsoft.Extensions.Hosting;

namespace SimpleAgent;

internal sealed class ConsoleWriterWorker(Channel<string> channel) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            Console.Write("You: ");
            var input = Console.ReadLine();
            if (input is not null)
            {
                await channel.Writer.WriteAsync(input, ct);
            }
        }
    }
}