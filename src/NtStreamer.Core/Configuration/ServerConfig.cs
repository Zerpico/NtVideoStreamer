namespace NtStreamer.Core.Configuration;

public interface ICreatableConfig<T>
{
    public T CreateDefault();
}

public enum LogLevelConfig
{
    None,
    Debug,
    Info,
    Warn,
    Error
}

public class ServerConfig : ICreatableConfig<ServerConfig>
{
    public HttpConfig Http { get; set; } = new();
    public RtspConfig Rtsp { get; set; } = new();
    public CommonConfig Common { get; set; } = new();

    public ServerConfig CreateDefault()
    {
        return new ServerConfig
        {
            Http = new(8080),
            Rtsp = new(8554),
            Common = new()
        };
    }
}

public record HttpConfig
{
    public int Port { get; init; } = 8080;
    public LogLevelConfig LogLevel { get; init; } = LogLevelConfig.Info;

    public HttpConfig() { } // Конструктор для IConfigure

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

    public RtspConfig() { } // Конструктор для IConfigure

    public RtspConfig(int port, LogLevelConfig logLevel = LogLevelConfig.Info)
    {
        Port = port;
        LogLevel = logLevel;
    }
}

public record CommonConfig
{
    public LogLevelConfig LogLevel { get; init; } = LogLevelConfig.Info;

    /// <summary> Количество GOP в кеше для новых подписчиков. </summary>
    public int CacheGops { get; init; } = 1;

    /// <summary> Максимум пакетов в кеше  </summary>
    public int CacheMaxPackets { get; init; } = 64;

    /// <summary> Максимальная длительность кеша в миллисекундах </summary>
    public long CacheMaxDurationMs { get; init; } = 3000;

    /// <summary> Порог количества подписчиков, при котором канал начинает раздавать пакеты в несколько потоков </summary>
    public int ParallelFanoutThreshold { get; init; } = 4;

    public CommonConfig() { } // Конструктор для IConfigure

    public CommonConfig(
        LogLevelConfig logLevel = LogLevelConfig.Info,
        int cacheGops = 1,
        int cacheMaxPackets = 64,
        long cacheMaxDurationMs = 3000,
        int parallelFanoutThreshold = 4)
    {
        LogLevel = logLevel;
        CacheGops = cacheGops;
        CacheMaxPackets = cacheMaxPackets;
        CacheMaxDurationMs = cacheMaxDurationMs;
        ParallelFanoutThreshold = parallelFanoutThreshold;
    }
}
