using Microsoft.Extensions.Logging;

namespace Mse.Tests.TestDoubles;

/// <summary>Captures logged messages/exceptions for test diagnostics (worker-thread exceptions are swallowed by <see cref="NtStreamer.Core.Abstractions.MediaSubscriberBase"/>, only surfacing via the logger).</summary>
internal sealed class CapturingLogger : ILogger
{
    public List<string> Messages { get; } = new();

    public IDisposable BeginScope<TState>(TState state) where TState : notnull => NullScope.Instance;
    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        var text = formatter(state, exception);
        Messages.Add(exception != null ? $"{logLevel}: {text} -- {exception}" : $"{logLevel}: {text}");
    }

    private sealed class NullScope : IDisposable
    {
        public static readonly NullScope Instance = new();
        public void Dispose() { }
    }
}
