using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NtStreamer.Core.Abstractions.Telemetry;
using NtStreamer.Telemetry.Abstractions;
using NtStreamer.Telemetry.Metrics;
using System.Diagnostics.Metrics;

namespace NtStreamer.Telemetry;

/// <summary>
/// Мост в OpenTelemetry: регистрирует наблюдаемые инструменты и на каждый scrape читает
/// готовый снимок агрегатора (<see cref="IStreamMetricsCatalog"/>), разворачивая его в плоский
/// список measurement'ов с тегами <c>channel</c>/<c>track</c>/<c>stage</c>. Сам ничего не
/// считает — только проецирует уже посчитанное. Единая точка сопоставления «мера → инструмент».
/// </summary>
public class StreamingMetrics : IStreamingMetrics, IHostedService
{
    private const string MeterName = "NtStreamer";

    private readonly Meter _meter;
    private readonly IStreamMetricsCatalog _catalog;
    private readonly IMetricsCollector _collector;
    private readonly ILogger<StreamingMetrics> _logger;

    public StreamingMetrics(IStreamMetricsCatalog catalog, IMetricsCollector collector, ILogger<StreamingMetrics> logger)
    {
        _catalog = catalog;
        _collector = collector;
        _logger = logger;
        _meter = new Meter(MeterName, "1.0");

        // ── Счётчики (монотонно растущие) → ObservableCounter: дашборд сам считает rate ──
        _meter.CreateObservableCounter("ntstreamer.stage.items", ObserveItems, "items",
            "Всего обработано элементов (packets/frames) по стадии");
        _meter.CreateObservableCounter("ntstreamer.stage.bytes", ObserveBytes, "bytes",
            "Всего байт по стадии");
        _meter.CreateObservableCounter("ntstreamer.stage.errors", ObserveErrors, "errors",
            "Всего ошибок/пропусков/дропов по стадии");
        _meter.CreateObservableCounter("ntstreamer.source.reconnects", ObserveReconnects, "events",
            "Всего переподключений источника");

        // ── Мгновенные значения → ObservableGauge ──
        _meter.CreateObservableGauge("ntstreamer.stage.bitrate", ObserveBitrate, "bit/s",
            "Битрейт по стадии, бит/с");
        _meter.CreateObservableGauge("ntstreamer.stage.duration", ObserveAvgDurationMs, "ms",
            "Среднее время операции по стадии (read/decode/encode), мс");

        // ── Метаданные трека (кодек/разрешение/fps) как info-gauge (значение всегда 1) ──
        _meter.CreateObservableGauge("ntstreamer.track.info", ObserveTrackInfo, "info",
            "Метаданные трека: кодек, разрешение, fps (в тегах)");

        // ── Подписчики: требуют джойна с реестром соединений, берём у коллектора ──
        _meter.CreateObservableGauge("ntstreamer.subscribers", () => _collector.GetSubscriberCounts(),
            description: "Число подписчиков по протоколу");

        _logger.LogInformation("StreamingMetrics initialized with Meter '{Meter}'", MeterName);
    }

    private static string StageTag(MetricsStage stage) => stage switch
    {
        MetricsStage.Source => "source",
        MetricsStage.Decode => "decode",
        MetricsStage.Encode => "encode",
        MetricsStage.Channel => "channel",
        _ => "unknown"
    };

    // ── Счётчики: отдаём для каждой существующей ячейки, включая нулевые значения,
    //    чтобы линия была стабильной и дашборд видел инструмент. ──

    private IEnumerable<Measurement<long>> ObserveItems()
    {
        foreach (var ch in _catalog.GetChannels())
            foreach (var s in ch.Stages)
                yield return new Measurement<long>(s.TotalItems, Tags(ch.Channel, s));
    }

    private IEnumerable<Measurement<long>> ObserveBytes()
    {
        foreach (var ch in _catalog.GetChannels())
            foreach (var s in ch.Stages)
                yield return new Measurement<long>(s.TotalBytes, Tags(ch.Channel, s));
    }

    private IEnumerable<Measurement<long>> ObserveErrors()
    {
        foreach (var ch in _catalog.GetChannels())
            foreach (var s in ch.Stages)
                yield return new Measurement<long>(s.Errors, Tags(ch.Channel, s));
    }

    private IEnumerable<Measurement<long>> ObserveReconnects()
    {
        foreach (var ch in _catalog.GetChannels())
            yield return new Measurement<long>(ch.SourceReconnects,
                new KeyValuePair<string, object?>("channel", ch.Channel));
    }

    // ── Gauge: мгновенное значение имеет смысл только там, где мера реально собиралась. ──

    private IEnumerable<Measurement<double>> ObserveBitrate()
    {
        foreach (var ch in _catalog.GetChannels())
            foreach (var s in ch.Stages)
                if (s.TotalBytes > 0)
                    yield return new Measurement<double>(s.Bitrate, Tags(ch.Channel, s));
    }

    private IEnumerable<Measurement<double>> ObserveAvgDurationMs()
    {
        foreach (var ch in _catalog.GetChannels())
            foreach (var s in ch.Stages)
                if (s.AvgDuration > TimeSpan.Zero)
                    yield return new Measurement<double>(s.AvgDuration.TotalMilliseconds, Tags(ch.Channel, s));
    }

    // Info-метрика: значение всегда 1, вся полезная нагрузка — в тегах (кодек/разрешение/fps).
    private IEnumerable<Measurement<int>> ObserveTrackInfo()
    {
        foreach (var ch in _catalog.GetChannels())
            foreach (var ti in ch.TrackInfos)
            {
                var tags = new List<KeyValuePair<string, object?>>(8)
                {
                    new("channel", ch.Channel),
                    new("track", ti.TrackIndex),
                    new("media_type", ti.MediaType.ToString()),
                    new("codec", ti.Codec.ToString())
                };
                if (ti.Width > 0 && ti.Height > 0)
                {
                    tags.Add(new("width", ti.Width));
                    tags.Add(new("height", ti.Height));
                    tags.Add(new("resolution", $"{ti.Width}x{ti.Height}"));
                }
                if (ti.FrameRate > 0)
                    tags.Add(new("fps", Math.Round(ti.FrameRate, 2)));
                if (ti.SampleRate > 0)
                    tags.Add(new("sample_rate", ti.SampleRate));
                if (ti.Channels > 0)
                    tags.Add(new("channels", ti.Channels));

                yield return new Measurement<int>(1, tags.ToArray());
            }
    }

    private static KeyValuePair<string, object?>[] Tags(string channel, StageTrackMetrics s) =>
    [
        new("channel", channel),
        new("track", s.TrackIndex),
        new("stage", StageTag(s.Stage))
    ];

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("StreamingMetrics hosted service started");
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("StreamingMetrics hosted service stopping");
        Dispose();
        return Task.CompletedTask;
    }

    public void Dispose() => _meter.Dispose();
}
