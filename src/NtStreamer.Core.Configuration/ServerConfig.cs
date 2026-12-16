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
    public RtmpConfig Rtmp { get; set; } = new();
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
        Rtmp = new(1935),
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

    /// <summary>
    /// Приводит конфиг к рабочему виду после загрузки: пути и значения, которые старые версии
    /// писали нулями. Нули в <see cref="CommonConfig"/> недопустимы для <c>MediaChannel</c>.
    /// </summary>
    public bool Normalize()
    {
        var changed = NormalizePaths();
        if (Common is null)
        {
            Common = new CommonConfig();
            changed = true;
        }
        else
        {
            changed |= Common.NormalizeLegacyValues();
        }

        if (Muxer is null)
        {
            Muxer = new MuxerConfig();
            changed = true;
        }
        else
        {
            changed |= Muxer.NormalizeLegacyValues();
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

public record RtmpConfig
{
    public int Port { get; set; } = 1935;
    public LogLevelConfig LogLevel { get; set; } = LogLevelConfig.Info;
    public RtmpConfig() { }
    public RtmpConfig(int port, LogLevelConfig logLevel = LogLevelConfig.Info)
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

    /// <summary>
    /// Конфиги старых версий писали в секцию нули, а <c>MediaChannel</c> требует положительные
    /// значения. Нули заменяются текущими значениями по умолчанию.
    /// </summary>
    public bool NormalizeLegacyValues()
    {
        var defaults = new CommonConfig();
        var changed = false;

        if (JournalMaxPackets <= 0) { JournalMaxPackets = defaults.JournalMaxPackets; changed = true; }
        if (JournalMaxBytes <= 0) { JournalMaxBytes = defaults.JournalMaxBytes; changed = true; }
        if (CacheGops <= 0) { CacheGops = defaults.CacheGops; changed = true; }
        if (CacheMaxDurationMs <= 0) { CacheMaxDurationMs = defaults.CacheMaxDurationMs; changed = true; }
        if (DispatcherGroups <= 0) { DispatcherGroups = defaults.DispatcherGroups; changed = true; }
        if (SubscriberMaxPackets <= 0) { SubscriberMaxPackets = defaults.SubscriberMaxPackets; changed = true; }
        if (SubscriberMaxBytes <= 0) { SubscriberMaxBytes = defaults.SubscriberMaxBytes; changed = true; }

        return changed;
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
/// Настройки упаковки потоков: тайминги MSE-муксеров и общие параметры
/// сегментной live-доставки (DASH сейчас, HLS позже).
/// </summary>
public record MuxerConfig
{
    /// <summary> Длина fMP4-фрагмента MSE (moof+mdat), мс </summary>
    public ulong Fmp4FragmentMs { get; set; } = 500;

    /// <summary> Целевая длина WebM Cluster'а MSE, мс. Cluster режется по видео-keyframe </summary>
    public long WebmClusterMs { get; set; } = 1000;

    /// <summary> Длина fMP4-сегмента для DASH/HLS, мс </summary>
    public int SegmentDurationMs { get; set; } = 2000;

    /// <summary> Количество сегментов в скользящем окне DASH/HLS </summary>
    public int WindowSegments { get; set; } = 8;

    /// <summary> Таймаут остановки неиспользуемого DASH/HLS-упаковщика, с </summary>
    public int IdleTimeoutSeconds { get; set; } = 60;

    /// <summary> Общий лимит памяти на буферы активных DASH/HLS-потоков, байт </summary>
    public long MaxTotalSegmentBytes { get; set; } = 256L * 1024 * 1024;

    /// <summary> Максимум одновременно активных DASH/HLS-упаковщиков </summary>
    public int MaxActiveStreams { get; set; } = 64;

    public MuxerConfig() { }

    public MuxerConfig(ulong fmp4FragmentMs = 500, long webmClusterMs = 1000)
    {
        Fmp4FragmentMs = fmp4FragmentMs;
        WebmClusterMs = webmClusterMs;
    }

    /// <summary>
    /// Приводит значения к безопасным: неверные настройки не должны ломать
    /// MSE-упаковку или сегментную доставку.
    /// </summary>
    public bool NormalizeLegacyValues()
    {
        var defaults = new MuxerConfig();
        var changed = false;

        if (Fmp4FragmentMs == 0 || Fmp4FragmentMs > 10_000)
        {
            Fmp4FragmentMs = defaults.Fmp4FragmentMs;
            changed = true;
        }
        if (WebmClusterMs <= 0 || WebmClusterMs > 30_000)
        {
            WebmClusterMs = defaults.WebmClusterMs;
            changed = true;
        }
        if (SegmentDurationMs is < 1000 or > 6000)
        {
            SegmentDurationMs = defaults.SegmentDurationMs;
            changed = true;
        }
        if (WindowSegments is < 3 or > 20)
        {
            WindowSegments = defaults.WindowSegments;
            changed = true;
        }
        if (IdleTimeoutSeconds is < 15 or > 3600)
        {
            IdleTimeoutSeconds = defaults.IdleTimeoutSeconds;
            changed = true;
        }
        const long minSegmentBudget = 16L * 1024 * 1024;
        if (MaxTotalSegmentBytes < minSegmentBudget)
        {
            MaxTotalSegmentBytes = defaults.MaxTotalSegmentBytes;
            changed = true;
        }
        if (MaxActiveStreams is < 1 or > 10_000)
        {
            MaxActiveStreams = defaults.MaxActiveStreams;
            changed = true;
        }

        return changed;
    }
}
