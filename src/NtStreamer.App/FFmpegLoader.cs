using System.Runtime.InteropServices;
using FFmpeg.AutoGen;
using Microsoft.Extensions.Logging;

namespace NtStreamer.App;

// Для библиотеки FFmpeg.AutoGen ОБЯЗАТЕЛЬНО нужно указать директорию с библиотеками для привязки
// иначе это просто не будет работать
// PLEASE!! Не трогайте здесь ничего

public class FFmpegEngine
{
    private const int AvLogBufferSize = 1 * 1024;
    private static bool _isInitialized;

    public static void Initialize(ILogger<FFmpegEngine> logger)
    {
        if (_isInitialized) return;

        //ищем путь до библиотек ffmpeg
        _isInitialized = FindFFmpegDir(logger, out var rootDir);

        if (!_isInitialized)
        {
            logger.LogError("Loading FFmpeg libraries failed");
            throw new Exception("Loading FFmpeg libraries failed");
        }

        ffmpeg.RootPath = rootDir;
        DynamicallyLoadedBindings.Initialize();

        //set logger for ffmpeg
        Logger.SetExternalLogger(logger);
        SetLoggerFFmpeg(Logger.GetLogLevel());

        try
        {
            Logger.Log($"FFmpeg loaded version: {ffmpeg.av_version_info()}", LogLevel.Information);
        }
        catch
        {
            Logger.Log("Failed FFmpeg function call error", LogLevel.Error);
            throw new Exception("Failed FFmpeg function call error");
        }
    }

    public FFmpegEngine(ILogger<FFmpegEngine> logger)
    {
        Initialize(logger);
    }

    /// <summary>Ищет библиотеки ffmpeg нужных версий.</summary>
    /// <param name="logger">Логгер.</param>
    /// <param name="rootDir">Найденная папка с библиотеками.</param>
    /// <returns>true, если путь до библиотек найден.</returns>
    private static bool FindFFmpegDir(ILogger logger, out string rootDir)
    {
        rootDir = string.Empty;
        bool result = false;
        string currentDir = AppContext.BaseDirectory;

        Dictionary<string, bool> foundLibraries = FunctionResolverBase.LibraryDependenciesMap
            .Where(x => x.Key != "postproc")
            .ToDictionary(k => k.Key, _ => false);
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
        {
            result = FindForExternalPath(logger, ref rootDir, foundLibraries);
        }
        return !result ? FindForInternalPath(ref rootDir, currentDir, foundLibraries) : result;
    }

    private static bool FindForExternalPath(ILogger? logger, ref string rootDir, Dictionary<string, bool> foundLibraries)
    {
        //на Linux будем искать ffmpeg в дистрибутиве 
        // следует прочитать файл /etc/ld.so.conf и файлЫ в папке /etc/ld.so.conf.d/ прочитать там пути и искать в них библиотеки ffmpeg
        const string globLdConfFile = "/etc/ld.so.conf";
        const string additionalLdConfDir = "/etc/ld.so.conf.d/";

        //читаем все файлы
        List<string> paths = [];
        if (File.Exists(globLdConfFile))
        {
            paths.AddRange(ParseConfigFile(globLdConfFile));
        }
        if (Directory.Exists(additionalLdConfDir))
        {
            foreach (var file in Directory.GetFiles(additionalLdConfDir))
            {
                paths.AddRange(ParseConfigFile(file));
            }
        }

        paths.AddRange(["/lib", "/lib64"]);

        logger?.LogDebug($"Find {paths.Count} paths to find ffmpeg library");

        foreach (var path in paths)
        {
            if (string.IsNullOrEmpty(path)) continue;

            logger?.LogDebug($"Get path '{path}'");

            int keyIterator = 0;
            foreach (var library in FunctionResolverBase.LibraryDependenciesMap)
            {
                keyIterator++;
                //пробуем получить библиотеки ffmpeg с названием и версией
                var libraryName = library.Key;
                var libraryVersion = ffmpeg.LibraryVersionMap[libraryName];

                string fullLibraryName = string.Empty;

                if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) fullLibraryName = GetNativeLibraryNameWindows(libraryName, libraryVersion);
                if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux)) fullLibraryName = GetNativeLibraryNameLinux(libraryName, libraryVersion);

                if (string.IsNullOrEmpty(fullLibraryName)) return false;

                //пытаемся найти библиотеку ffmpeg в папке
                if (File.Exists(Path.Combine(path, fullLibraryName)))
                {
                    foundLibraries[library.Key] = true;
                    rootDir = path;
                    logger?.LogDebug($"Find {fullLibraryName} in path: '{path}'");
                }
                if (keyIterator == FunctionResolverBase.LibraryDependenciesMap.Count && !foundLibraries[library.Key])
                    logger?.LogDebug($"Can't find libraries in path '{path}'");
            }
            if (foundLibraries.All(k => k.Value))
                return true;
        }
        return false;
    }

    private static IEnumerable<string> ParseConfigFile(string pathFile)
    {
        IList<string> lines = new List<string>();
        var reader = new StringReader(File.ReadAllText(pathFile));
        var line = reader.ReadLine();
        while (line != null)
        {
            line = line.TrimStart();
            if (line.Length != 0 && !line.StartsWith("#") && !line.StartsWith("include"))
            {
                lines.Add(line);
            }
            line = reader.ReadLine();
        }

        return lines;
    }

    private static bool FindForInternalPath(ref string rootDir, string currentDir, Dictionary<string, bool> foundLibraries)
    {
        // In a single-file publish, bundled native libraries are extracted to a temporary
        // directory. The host exposes that directory through NATIVE_DLL_SEARCH_DIRECTORIES.
        string[] nativeSearchDirectories = (AppContext.GetData("NATIVE_DLL_SEARCH_DIRECTORIES") as string ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        foreach (var library in FunctionResolverBase.LibraryDependenciesMap)
        {
            //пробуем получить библиотеки ffmpeg с названием и версией
            var libraryName = library.Key;
            var libraryVersion = ffmpeg.LibraryVersionMap[libraryName];

            string fullLibraryName = string.Empty;

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) fullLibraryName = GetNativeLibraryNameWindows(libraryName, libraryVersion);
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux)) fullLibraryName = GetNativeLibraryNameLinux(libraryName, libraryVersion);

            if (string.IsNullOrEmpty(fullLibraryName)) return false;

            //пытаемся найти библиотеку ffmpeg в текущей папке
            if (File.Exists(Path.Combine(currentDir, fullLibraryName)))
            {
                foundLibraries[library.Key] = true;
                rootDir = currentDir;
            }
            else
            {
                foreach (var searchDirectory in nativeSearchDirectories)
                {
                    if (!File.Exists(Path.Combine(searchDirectory, fullLibraryName)))
                        continue;

                    foundLibraries[library.Key] = true;
                    rootDir = searchDirectory;
                    break;
                }

                //пытаемся найти библиотеку ffmpeg в папке runtimes
                var osFolder = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "win" : "linux";
                if (!foundLibraries[library.Key] &&
                    File.Exists(Path.Combine(currentDir, "runtimes", $"{osFolder}-{GetNameBitProcess()}", "native", fullLibraryName)))
                {
                    foundLibraries[library.Key] = true;
                    rootDir = Path.Combine(currentDir, "runtimes", $"{osFolder}-{GetNameBitProcess()}", "native");
                }
            }
        }

        return foundLibraries.All(k => k.Value);
    }

    /// <summary>Переопределяет callback логов ffmpeg и выставляет уровень.</summary>
    /// <param name="level">Уровень логов.</param>
    public static void SetLoggerFFmpeg(LogLevel level)
    {
        ffmpeg.av_log_set_level(level.Convert());
        ffmpeg.av_log_set_callback(LogFFmpeg);
    }

    internal static unsafe av_log_set_callback_callback LogFFmpeg = (p0, level, format, vl) =>
    {
        if (level > ffmpeg.av_log_get_level()) return;

        byte* buffer = stackalloc byte[AvLogBufferSize];
        int printPrefix = 1;
        ffmpeg.av_log_format_line2(p0, level, format, vl, buffer, AvLogBufferSize, &printPrefix);
        var line = Marshal.PtrToStringUTF8((IntPtr)buffer);
        if (line == null)
            return;

        if (line[^1] == '\n')
            line = line.Remove(line.Length - 1, 1);
        Logger.Log(line, level.Convert());
    };

    private static string GetNameBitProcess() => RuntimeInformation.ProcessArchitecture.ToString().ToLower();
    private static string GetNativeLibraryNameLinux(string libraryName, int version) => $"lib{libraryName}.so.{version}";
    private static string GetNativeLibraryNameWindows(string libraryName, int version) => $"{libraryName}-{version}.dll";
}

internal static class Logger
{
    private static LogLevel _logLevel = LogLevel.Information;
    private static ILogger? _logger;

    internal static void SetExternalLogger(ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        _logger = logger;
        _logLevel = _logger.GetLogLevel();
    }

    internal static LogLevel GetLogLevel() => _logLevel;

    internal static void Log(string msg, LogLevel logLevel)
    {
        _logger?.Log(logLevel, msg);
    }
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
            ffmpeg.AV_LOG_VERBOSE => LogLevel.Debug,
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
