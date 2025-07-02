using System.Runtime.InteropServices;
using FFmpeg.AutoGen;
using Microsoft.Extensions.Logging;
using NtStreamer.Codec.Utils;

namespace NtStreamer.Codec;

// Для библиотеки FFmpeg.AutoGen ОБЯЗАТЕЛЬНО нужно указать директорию с библиотеками для привязки
// иначе это просто не будет работать
// PLEASE!! Не трогайте здесь ничего

public class FFmpegEngine
{
    private const int AvLogBufferSize = 1 * 1024;
    private static bool _isInitialized = false;

    public static void Initialize(ILogger<FFmpegEngine>? logger = null, LogLevel level = LogLevel.Information)
    {
        if (_isInitialized) return;

        //ищем путь до библиотек ffmpeg
        _isInitialized = FindFFmpegDir(logger, out var rootDir);

        if (!_isInitialized)
        {
            logger?.LogError("Loading FFmpeg libraries failed");
            throw new Exception("Loading FFmpeg libraries failed");
        }

        ffmpeg.RootPath = rootDir;
        DynamicallyLoadedBindings.Initialize();


        //set logger for ffmpeg
        if (logger != null)
        {
            Logger.SetExternalLogger(logger);
        }
        else Logger.SetLogLevel(level);
        SetLoggerFFmpeg(Logger.GetLogLevel());

        try
        {
            var ver = ffmpeg.avcodec_version();
            Logger.Log($"FFmpeg loaded version: {ffmpeg.av_version_info()}", LogLevel.Information);
        }
        catch
        {
            Logger.Log("Failed FFmpeg function call error", LogLevel.Error);
            throw new Exception("Failed FFmpeg function call error");
        }
    }

    public FFmpegEngine(ILogger<FFmpegEngine>? logger = null, LogLevel level = LogLevel.Information)
    {
        Initialize();
    }

    /// <summary> Метод ищем библиотеки ffmpeg нужных версий </summary>
    /// <param name="rootDir">искомая папка</param>
    /// <returns>true - если путь до библиотек найден</returns>
    private static bool FindFFmpegDir(ILogger? logger, out string rootDir)
    {
        rootDir = string.Empty;
        bool result = false;
        string currentDir = AppContext.BaseDirectory;

        Dictionary<string, bool> foundLibraries = FunctionResolverBase.LibraryDependenciesMap
            .Where(x => x.Key != "postproc")
            .ToDictionary(k => k.Key, k => false);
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
        List<string> paths = new List<string>();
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

        paths.AddRange(new[] { "/lib", "/lib64" });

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
                if (keyIterator == FunctionResolverBase.LibraryDependenciesMap.Count && foundLibraries[library.Key] != true)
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
                //пытаемся найти библиотеку ffmpeg в папке runtimes
                var osFolder = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "win" : "linux";
                if (File.Exists(Path.Combine(currentDir, "runtimes", $"{osFolder}-{GetNameBitProcess()}", "native", fullLibraryName)))
                {
                    foundLibraries[library.Key] = true;
                    rootDir = Path.Combine(currentDir, "runtimes", $"{osFolder}-{GetNameBitProcess()}", "native");
                }
            }
        }

        return foundLibraries.All(k => k.Value);
    }

    /// <summary> Переопределение метода вывода логов от ffmpeg вызовов </summary>
    /// <param name="level"></param>
    public static void SetLoggerFFmpeg(LogLevel level)
    {
        //устанавливаем callback логов и выставляем уровень логов
        ffmpeg.av_log_set_level(level.Convert());
        ffmpeg.av_log_set_callback(LogFFmpeg);
    }

    internal static unsafe av_log_set_callback_callback LogFFmpeg = (p0, level, format, vl) =>
    {
        if (level > ffmpeg.av_log_get_level()) return;

        byte* buffer = stackalloc byte[AvLogBufferSize];
        int printPrefix = 1;
        ffmpeg.av_log_format_line2(p0, level, format, vl, buffer, AvLogBufferSize, &printPrefix);
        var line = PtrHelpers.BytePtrToStringUtf8(buffer);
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