namespace NtStreamer.Telemetry.Gpu;

/// <summary>
/// Оркестратор: один раз (и по требованию повторно) собирает статический снапшот
/// и далее отдаёт свежие снимки.
/// </summary>
public sealed class GpuMonitor : IDisposable
{
    private readonly IGpuMetricsProvider _provider;

    public GpuMonitor(IGpuMetricsProvider provider) => _provider = provider;

    public string ProviderName => _provider.Name;

    public IReadOnlySet<GpuEngine> SupportedEngines => _provider.SupportedEngines;

    public ValueTask DiscoverAsync(CancellationToken cancellationToken) =>
        _provider.DiscoverAsync(cancellationToken);

    public ValueTask<GpuSnapshot> SampleAsync(CancellationToken cancellationToken) =>
        _provider.SampleAsync(cancellationToken);

    public void Dispose() => _provider.Dispose();
}
