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
    public HttpConfig Http { get; set; } = new();
    public RtspConfig Rtsp { get; set; } = new();
    public CommonConfig Common { get; set; } = new();
    public StorageConfig Storage { get; set; } = new();
    public MuxerConfig Muxer { get; set; } = new();
    public List<SourceConfig> Sources { get; set; } = [];

    public ServerConfig() { }

    public ServerConfig CreateDefault() => new()
    {
        Http = new(8080),
        Rtsp = new(8554),
        Common = new(),
        Storage = new(),
        Muxer = new(),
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
    public int Port { get; init; } = 8080;
    public LogLevelConfig LogLevel { get; init; } = LogLevelConfig.Info;
    public HttpConfig() { }
    public HttpConfig(int port, LogLevelConfig logLevel = LogLevelConfig.Info)
    {
        Port = port;
        LogLevel = logLevel;
    }
}

public record RtspConfig
{
    public int Port { get; init; } = 8554;
    public LogLevelConfig LogLevel { get; init; } = LogLevelConfig.Info;
    public RtspConfig() { }
    public RtspConfig(int port, LogLevelConfig logLevel = LogLevelConfig.Info)
    {
        Port = port;
        LogLevel = logLevel;
    }
}

public record CommonConfig
{
    public LogLevelConfig LogLevel { get; init; } = LogLevelConfig.Info;
    public int CacheGops { get; init; } = 1;
    public int CacheMaxPackets { get; init; } = 64;
    public long CacheMaxDurationMs { get; init; } = 3000;
    public int ParallelFanoutThreshold { get; init; } = 4;
    public CommonConfig() { }
    public CommonConfig(LogLevelConfig logLevel = LogLevelConfig.Info, int cacheGops = 1, int cacheMaxPackets = 64,
        long cacheMaxDurationMs = 3000, int parallelFanoutThreshold = 4)
    {
        LogLevel = logLevel;
        CacheGops = cacheGops;
        CacheMaxPackets = cacheMaxPackets;
        CacheMaxDurationMs = cacheMaxDurationMs;
        ParallelFanoutThreshold = parallelFanoutThreshold;
    }
}

public record StorageConfig
{
    public string RootPath { get; init; } = "media";
    public StorageConfig() { }
    public StorageConfig(string rootPath)
    {
        RootPath = rootPath;
    }
}

/// <summary>
/// Тайминги MSE-муксеров: определяют компромисс «задержка ↔ накладные расходы».
/// Меньшие значения — быстрее старт и плавнее поток, но больше сообщений по WebSocket.
/// </summary>
public record MuxerConfig
{
    /// <summary>Длина fMP4-фрагмента (moof+mdat), мс.</summary>
    public ulong Fmp4FragmentMs { get; init; } = 300;

    /// <summary>
    /// Целевая длина WebM Cluster'а, мс. Cluster режется на видео-keyframe по достижении
    /// этой длительности; байты отдаются частями, не дожидаясь конца кластера.
    /// </summary>
    public long WebmClusterMs { get; init; } = 1000;

    public MuxerConfig() { }

    public MuxerConfig(ulong fmp4FragmentMs = 300, long webmClusterMs = 1000)
    {
        Fmp4FragmentMs = fmp4FragmentMs;
        WebmClusterMs = webmClusterMs;
    }
}
