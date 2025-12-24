using Microsoft.Extensions.Logging;

namespace NtStreamer.Common.Log;

public class Logger
{
    private ILoggerFactory? _factory = null;
    private ILogger? _logger = null;
    // Singleton instance
    private static readonly Lazy<Logger> Value = new(() => new Logger());
    public static Logger Instance => Value.Value;

    private Logger() { }
    public static void SetLoggerFactory(ILoggerFactory factory)
    {
        Instance.SetLoggerFactoryInternal(factory);
    }

    private void SetLoggerFactoryInternal(ILoggerFactory factory)
    {
        _factory = factory;
        _logger = _factory.CreateLogger("NtStreamer.Common");
    }


    public static ILogger<T> CreateLogger<T>() => Instance.CreateLoggerInternal<T>();
    private ILogger<T> CreateLoggerInternal<T>()
    {
        ArgumentNullException.ThrowIfNull(_factory);
        return _factory.CreateLogger<T>();
    }

    public static ILogger CreateLogger(Type type) => Instance.CreateLoggerInternal(type);
    public ILogger CreateLoggerInternal(Type type)
    {
        ArgumentNullException.ThrowIfNull(_factory);
        return _factory.CreateLogger(type);
    }

    public static ILogger CreateLogger(string category) => Instance.CreateLoggerInternal(category);
    public ILogger CreateLoggerInternal(string category)
    {
        ArgumentNullException.ThrowIfNull(_factory);
        return _factory.CreateLogger(category);
    }

    public static void LogInformation(string? message, params object?[] args) => Instance._logger?.LogInformation(message, args);
    public static void LogInformation(Exception? exception, string? message, params object?[] args) => Instance._logger?.LogInformation(exception, message, args);

    public static void LogWarning(string? message, params object?[] args) => Instance._logger?.LogWarning(message, args);
    public static void LogWarning(Exception? exception, string? message, params object?[] args) => Instance._logger?.LogWarning(exception, message, args);

    public static void LogError(string? message, params object?[] args) => Instance._logger?.LogError(message, args);
    public static void LogError(Exception? exception, string? message, params object?[] args) => Instance._logger?.LogError(exception, message, args);

    public static void LogDebug(string? message, params object?[] args) => Instance._logger?.LogDebug(message, args);
    public static void LogDebug(Exception? exception, string? message, params object?[] args) => Instance._logger?.LogDebug(exception, message, args);

    public static void Log(LogLevel logLevel, string? message, params object?[] args) => Instance._logger?.Log(logLevel, message, args);
    public static void Log(LogLevel logLevel, Exception? exception, string? message, params object?[] args) => Instance._logger?.Log(logLevel, exception, message, args);
}