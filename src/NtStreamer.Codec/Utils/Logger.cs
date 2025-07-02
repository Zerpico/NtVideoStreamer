using FFmpeg.AutoGen;
using Microsoft.Extensions.Logging;

namespace NtStreamer.Codec.Utils;

internal static class Logger
{
    private static LogLevel _logLevel = LogLevel.Information;
    private static ILogger? _logger = null;
    private static readonly Dictionary<LogLevel, string> LogLevels = new();
    private const string DateFormat = "HH:mm:ss.fff";
    private static readonly ConsoleColor DefaultForegroundColor;
    private static readonly ConsoleColor DefaultBackgroundColor;
    static Logger()
    {
        DefaultForegroundColor = Console.ForegroundColor;
        DefaultBackgroundColor = Console.BackgroundColor;

        foreach (LogLevel level
            in Enum.GetValues(typeof(LogLevel)))
        {
            switch (level)
            {
                case LogLevel.Trace:
                    LogLevels.Add(level, "TRC");
                    break;
                case LogLevel.Debug:
                    LogLevels.Add(level, "DBG");
                    break;
                case LogLevel.Information:
                    LogLevels.Add(level, "INF");
                    break;
                case LogLevel.Warning:
                    LogLevels.Add(level, "WRN");
                    break;
                case LogLevel.Error:
                    LogLevels.Add(level, "ERR");
                    break;
                case LogLevel.Critical:
                    LogLevels.Add(level, "CRT");
                    break;
            }
        }
    }

    internal static void SetExternalLogger(ILogger logger)
    {
        if (logger == null)
            throw new ArgumentNullException(nameof(logger));

        _logger = logger;
        _logLevel = _logger.GetLogLevel();
    }

    internal static void SetLogLevel(LogLevel level) => _logLevel = level;
    internal static LogLevel GetLogLevel() => _logLevel;

    internal static void Log(string msg, LogLevel logLevel)
    {
        if (_logger != null)
            _logger.Log(logLevel, msg);

        else if (logLevel >= _logLevel)
        {
            Console.ForegroundColor = ConsoleColor.DarkGray;
            Console.Write($"[{DateTime.Now.ToString(DateFormat)} ");
            Console.ForegroundColor = ConsoleColor.White;

            Console.BackgroundColor = GetBackGroundColor(logLevel);
            Console.Write($"{LogLevels[logLevel]}");
            Console.BackgroundColor = DefaultBackgroundColor;

            Console.ForegroundColor = ConsoleColor.DarkGray;
            Console.Write("] ");
            Console.ForegroundColor = DefaultForegroundColor;
            Console.WriteLine(msg);
        }
    }

    private static ConsoleColor GetBackGroundColor(LogLevel logLevel)
    {
        return logLevel switch
        {
            LogLevel.Trace => ConsoleColor.DarkGray,
            LogLevel.Debug => ConsoleColor.DarkGray,
            LogLevel.Information => ConsoleColor.DarkBlue,
            LogLevel.Warning => ConsoleColor.DarkYellow,
            LogLevel.Error => ConsoleColor.DarkRed,
            LogLevel.Critical => ConsoleColor.DarkRed,
            _ => DefaultBackgroundColor
        };
    }
}

internal class LogHandler
{
    public string Prefix;

    public LogHandler(string prefix = "")
        => Prefix = prefix;

    public void Log(string msg, LogLevel level) => Logger.Log($"{Prefix}{msg}", level);

    public void Trace(string msg) => Logger.Log($"{Prefix}{msg}", LogLevel.Trace);
    public void Debug(string msg) => Logger.Log($"{Prefix}{msg}", LogLevel.Debug);
    public void Info(string msg) => Logger.Log($"{Prefix}{msg}", LogLevel.Information);
    public void Warn(string msg) => Logger.Log($"{Prefix}{msg}", LogLevel.Warning);
    public void Error(string msg) => Logger.Log($"{Prefix}{msg}", LogLevel.Error);
    public void Critical(string msg) => Logger.Log($"{Prefix}{msg}", LogLevel.Critical);
}

internal static class LogExtention
{
    internal static int Convert(this LogLevel level)
    {
        return level switch
        {
            LogLevel.Trace => ffmpeg.AV_LOG_TRACE,
            LogLevel.Debug => ffmpeg.AV_LOG_DEBUG,
            LogLevel.Information => ffmpeg.AV_LOG_INFO,
            LogLevel.Warning => ffmpeg.AV_LOG_WARNING,
            LogLevel.Error => ffmpeg.AV_LOG_ERROR,
            LogLevel.Critical => ffmpeg.AV_LOG_FATAL,
            LogLevel.None => ffmpeg.AV_LOG_QUIET,
            _ => ffmpeg.AV_LOG_QUIET
        };
    }

    internal static LogLevel Convert(this int level)
    {
        return level switch
        {
            ffmpeg.AV_LOG_QUIET => LogLevel.None,
            ffmpeg.AV_LOG_FATAL => LogLevel.Critical,
            ffmpeg.AV_LOG_ERROR => LogLevel.Error,
            ffmpeg.AV_LOG_WARNING => LogLevel.Warning,
            ffmpeg.AV_LOG_INFO => LogLevel.Information,
            ffmpeg.AV_LOG_VERBOSE => LogLevel.Information,
            ffmpeg.AV_LOG_DEBUG => LogLevel.Debug,
            ffmpeg.AV_LOG_TRACE => LogLevel.Trace,
            _ => LogLevel.None
        };
    }

    internal static LogLevel GetLogLevel(this ILogger logger)
    {
        if (logger.IsEnabled(LogLevel.Trace))
            return LogLevel.Trace;
        if (logger.IsEnabled(LogLevel.Debug))
            return LogLevel.Debug;
        if (logger.IsEnabled(LogLevel.Information))
            return LogLevel.Information;
        if (logger.IsEnabled(LogLevel.Warning))
            return LogLevel.Warning;
        if (logger.IsEnabled(LogLevel.Error))
            return LogLevel.Error;
        if (logger.IsEnabled(LogLevel.Critical))
            return LogLevel.Critical;
        //and another
        return LogLevel.None;
    }
}