namespace NtStreamer.Telemetry.Gpu;

/// <summary>
/// Источник метрик по GPU. Провайдер отдаёт только те метрики, которые реально умеет:
/// если на платформе нет, например, данных по encode/decode, этих движков просто не будет
/// в <see cref="GpuInfo.Utilization"/>, а <see cref="SupportedEngines"/> будет уже.
/// </summary>
public interface IGpuMetricsProvider : IDisposable
{
    /// <summary> Имя провайдера, например "windows-dxgi-pdh" </summary>
    string Name { get; }

    /// <summary> Движки, по которым провайдер умеет отдавать нагрузку </summary>
    IReadOnlySet<GpuEngine> SupportedEngines { get; }

    /// <summary>
    /// Собрать (или пересобрать) статический снапшот железа: обнаружение адаптеров и их
    /// источников. Первый вызов обязателен; повторный - для переоткрытия протухших хэндлов
    /// (обновление драйвера, hot-plug). Должен корректно переинициализировать бэкенды.
    /// </summary>
    ValueTask DiscoverAsync(CancellationToken cancellationToken);

    /// <summary>Собрать актуальный снапшот (статика + свежая динамика).</summary>
    ValueTask<GpuSnapshot> SampleAsync(CancellationToken cancellationToken);
}
