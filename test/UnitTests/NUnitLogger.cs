namespace UnitTests;

using Microsoft.Extensions.Logging;
using NUnit.Framework;

public sealed class NUnitLogger<T>(LogLevel minLevel = LogLevel.Information) : ILogger<T>
{
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel >= minLevel;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        if (!IsEnabled(logLevel))
            return;

        var message = $"[{logLevel}] {typeof(T).Name}: {formatter(state, exception)}";
        if (exception is not null)
            message += $"{Environment.NewLine}{exception}";

        TestContext.Out.WriteLine(message);
    }
}