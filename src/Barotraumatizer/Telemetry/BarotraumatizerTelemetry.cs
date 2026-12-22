using System.Diagnostics;

namespace Barotraumatizer.Telemetry;

public static class BarotraumatizerTelemetry
{
    public const string AgentSourceName = "Barotraumatizer.RagAgent";
    public const string AiClientSourceName = "Barotraumatizer.AI";
    public static readonly ActivitySource Source = new(AgentSourceName);
}