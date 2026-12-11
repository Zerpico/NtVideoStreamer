using System.Text.Json.Serialization;

namespace NtStreamer.Core.Configuration;

public interface ICreatableConfig<T>
{
    public T CreateDefault();
}

public enum LogLevelConfig
{
    None, Debug, Info, Warn, Error
}

public class ServerConfig : ICreatableConfig<ServerConfig>
{
    /// <summary>Публичный base URL для ссылок «поделиться». Пустое значение использует origin запроса.</summary>
    public string? PublicBaseUrl { get; set; }

    public HttpConfig Http { get; set; } = new();
    public RtspConfig Rtsp { get; set; } = new();
    public CommonConfig Common { get; set; } = new();
    public StorageConfig Storage { get; set; } = new();
    public MuxerConfig Muxer { get; set; } = new();
    public RealtimeConfig Realtime { get; set; } = new();
    public List<SourceConfig> Sources { get; set; } = [];

    public ServerConfig() { }

    public ServerConfig WithSources(List<SourceConfig> sources)
    {
        var copy = (ServerConfig)MemberwiseClone();
        copy.Sources = sources;
        return copy;
    }

    public ServerConfig CreateDefault() => new()
    {
        Http = new(8080),
        Rtsp = new(8554),
        Common = new(),
        Storage = new(),
        Muxer = new(),
        Realtime = new(),
        Sources = [new GeneratorSourceConfig { Path = "test", Width = 640, Height = 480, Fps = 25 }]
    };

    public bool NormalizePaths()
    {
        var changed = false;
        foreach (var source in Sources)
        {
            var normalized = SourceConfig.NormalizePath(source.Path);
            if (!string.Equals(source.Path, normalized, StringComparison.Ordinal))
            {
                source.Path = normalized;
                changed = true;
            }
        }
        return changed;
    }
}

public record HttpConfig
{
    public int Port { get; set; } = 8080;
    public LogLevelConfig LogLevel { get; set; } = LogLevelConfig.Info;
    public HttpConfig() { }
    public HttpConfig(int port, LogLevelConfig logLevel = LogLevelConfig.Info)
    {
        Port = port;
        LogLevel = logLevel;
    }
}

public record RtspConfig
{
    public int Port { get; set; } = 8554;
    public LogLevelConfig LogLevel { get; set; } = LogLevelConfig.Info;
    public RtspConfig() { }
    public RtspConfig(int port, LogLevelConfig logLevel = LogLevelConfig.Info)
    {
        Port = port;
        LogLevel = logLevel;
    }
}

public record CommonConfig
{
    public LogLevelConfig LogLevel { get; set; } = LogLevelConfig.Info;
    public int CacheGops { get; set; } = 1;
    public long CacheMaxDurationMs { get; set; } = 3000;
    public int JournalMaxPackets { get; set; } = 4096;
    public int DispatcherGroups { get; set; } = 1;
    public int SubscriberMaxPackets { get; set; } = 4096;
    public long SubscriberMaxBytes { get; set; } = 32L * 1024 * 1024;
    public long JournalMaxBytes { get; set; } = 32L * 1024 * 1024;
    public CommonConfig() { }
    public CommonConfig(LogLevelConfig logLevel = LogLevelConfig.Info, int cacheGops = 1,
        long cacheMaxDurationMs = 3000)
    {
        LogLevel = logLevel;
        CacheGops = cacheGops;
        CacheMaxDurationMs = cacheMaxDurationMs;
    }
}

public record StorageConfig
{
    public const long DefaultMaxUploadBytes = 2L * 1024 * 1024 * 1024;

    public string RootPath { get; set; } = "media";

    /// <summary>Максимальный размер одного загружаемого файла, байт. 0 - значение по умолчанию.</summary>
    public long MaxUploadBytes { get; set; } = DefaultMaxUploadBytes;

    /// <summary>Максимальный суммарный объём хранилища, байт. 0 - без ограничения.</summary>
    public long MaxTotalBytes { get; set; } = 0;

    /// <summary>Действующий лимит файла: 0 в конфиге означает <see cref="DefaultMaxUploadBytes"/>.</summary>
    [JsonIgnore]
    public long EffectiveMaxUploadBytes => MaxUploadBytes > 0 ? MaxUploadBytes : DefaultMaxUploadBytes;

    public StorageConfig() { }

    public StorageConfig(string rootPath, long maxUploadBytes = DefaultMaxUploadBytes, long maxTotalBytes = 0)
    {
        RootPath = rootPath;
        MaxUploadBytes = maxUploadBytes;
        MaxTotalBytes = maxTotalBytes;
    }
}

/// <summary>
/// Тайминги MSE-муксеров: меньше - быстрее старт и плавнее поток, но больше сообщений по WebSocket.
/// </summary>
public record MuxerConfig
{
    /// <summary> Длина fMP4-фрагмента (moof+mdat), мс </summary>
    public ulong Fmp4FragmentMs { get; set; } = 500;

    /// <summary> Целевая длина WebM Cluster'а, мс. Cluster режется по видео-keyframe </summary>
    public long WebmClusterMs { get; set; } = 1000;

    public MuxerConfig() { }

    public MuxerConfig(ulong fmp4FragmentMs = 500, long webmClusterMs = 1000)
    {
        Fmp4FragmentMs = fmp4FragmentMs;
        WebmClusterMs = webmClusterMs;
    }
}
