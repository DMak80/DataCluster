using Microsoft.Extensions.Logging;

namespace DataCluster.EtcdNode.UnitTests.Fakes;

/// <summary>Тестовый логгер: сохраняет level и rendered message для
/// ассертов отказов/причин (парсер, seed skip).</summary>
internal sealed class CapturingLogger<T> : ILogger<T>, IDisposable
{
    private sealed record Scope(string Message) : IDisposable
    {
        public void Dispose() { }
    }

    public List<(LogLevel Level, string Message)> Entries { get; } = [];

    public IReadOnlyList<string> Messages => [.. Entries.Select(e => e.Message)];

    public void Clear() => Entries.Clear();

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull
        => new Scope(state.ToString() ?? string.Empty);

    public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
        => Entries.Add((logLevel, formatter(state, exception)));

    public void Dispose() { }
}

internal sealed class CapturingLoggerProvider : ILoggerProvider
{
    public List<(LogLevel Level, string Message)> Entries { get; } = [];

    public ILogger CreateLogger(string categoryName) => new ForwardingLogger(Entries);

    public void Dispose() { }

    private sealed class ForwardingLogger(List<(LogLevel Level, string Message)> entries) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
            => entries.Add((logLevel, formatter(state, exception)));
    }
}
