using Microsoft.Extensions.Logging;

namespace UAI.ZeroVP.Tests.Helpers;

/// <summary>An <see cref="ILogger{TCategoryName}"/> that records every log entry for assertions.</summary>
public sealed class TestLogger<T> : ILogger<T>
{
    public List<(LogLevel Level, string Message, Exception? Exception)> Logs { get; } = new();

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        Logs.Add((logLevel, formatter(state, exception), exception));
    }
}
