using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NtStreamer.Telemetry.Gpu;

namespace NtStreamer.Telemetry.System;

/// <summary>
/// Сбор системных метрик. Три независимых цикла с разной частотой пишут каждый свой блок
/// в отдельное <c>volatile</c>-поле, а <see cref="GetCurrentSnapshot"/> собирает из них
/// снимок на чтении (без локов и без lost update):
/// <list type="bullet">
///   <item>host (2 с) — ОС, загрузка машины, ресурсы процесса, память машины;</item>
///   <item>network (2 с) — сетевые интерфейсы (скорости считаются по дельте);</item>
///   <item>GPU (5 с) — адаптеры, обнаруженные один раз и переоткрываемые раз в час/по ошибке.</item>
/// </list>
/// <see cref="PeriodicTimer"/> не накладывает тики, поэтому блокирующий сбор GPU (PDH ждёт
/// зазор до 250 мс) не мешает остальным блокам.
/// </summary>
public class SystemMetricsCollector : BackgroundService, ISystemMetricsCollector
{
    // ── Частота циклов. Разные метрики имеют разную стоимость, поэтому и разные такты. ──

    private static readonly TimeSpan HostInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan NetworkInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan GpuInterval = TimeSpan.FromSeconds(5);

    /// <summary>Переоткрытие адаптеров GPU (протухшие хэндлы после обновления драйвера/hot-plug).</summary>
    private static readonly TimeSpan GpuRediscoverInterval = TimeSpan.FromHours(1);

    /// <summary>Пауза перед повторной попыткой после неудачного переоткрытия, чтобы не долбить источник.</summary>
    private static readonly TimeSpan GpuRediscoverBackoff = TimeSpan.FromMinutes(1);

    private readonly ILogger<SystemMetricsCollector> _logger;
    private readonly Process _process;
    private readonly MachineCpuSampler _machineCpu = new();
    private readonly DateTime _startTime;

    // ── Состояние host-цикла (загрузка CPU процесса) ──
    private TimeSpan _lastCpuTime;
    private DateTime _lastCpuCheckTime;

    // ── Состояние network-цикла: прошлые счётчики байт по интерфейсам ──
    private readonly Dictionary<string, (long Received, long Sent)> _lastNetCounters = new(StringComparer.Ordinal);
    private DateTime _lastNetCheckTime;

    // ── GPU ──
    private GpuMonitor? _gpuMonitor;

    // ── Публикуемые блоки: каждый цикл пишет только свой, читаются без блокировок ──
    private volatile OsMetrics _os = EmptyOs();
    private volatile CpuMetrics _cpu = EmptyCpu();
    private volatile ProcessMetrics _processMetrics = EmptyProcess();
    private volatile MemoryMetrics _memory = EmptyMemory();
    private volatile IReadOnlyList<NetworkMetrics> _network = Array.Empty<NetworkMetrics>();
    private volatile IReadOnlyList<GpuInfo> _gpu = Array.Empty<GpuInfo>();

    public SystemMetricsCollector(ILogger<SystemMetricsCollector> logger)
    {
        _logger = logger;
        _process = Process.GetCurrentProcess();
        _lastCpuTime = _process.TotalProcessorTime;
        _lastCpuCheckTime = DateTime.UtcNow;
        _startTime = _process.StartTime.ToUniversalTime();

        _os = new OsMetrics
        {
            Description = RuntimeInformation.OSDescription,
            Version = Environment.OSVersion.Version.ToString(),
            Type = GetOperatingSystem(),
            Architecture = RuntimeInformation.ProcessArchitecture.ToString()
        };
    }

    public SystemMetricsSnapshot GetCurrentSnapshot() => new()
    {
        Os = _os,
        Cpu = _cpu,
        Process = _processMetrics,
        Memory = _memory,
        Network = _network,
        Gpu = _gpu
    };

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Baseline: сразу заполняем блоки, чтобы первый HTTP-запрос не отдавал пустоту.
        CollectHostMetrics();
        CollectNetworkMetrics();
        await InitializeGpuAsync(stoppingToken).ConfigureAwait(false);

        _logger.LogInformation(
            "SystemMetricsCollector started (host {Host}s, network {Net}s, gpu {Gpu}s)",
            HostInterval.TotalSeconds, NetworkInterval.TotalSeconds, GpuInterval.TotalSeconds);

        await Task.WhenAll(
            HostLoopAsync(stoppingToken),
            NetworkLoopAsync(stoppingToken),
            GpuLoopAsync(stoppingToken)).ConfigureAwait(false);

        _logger.LogInformation("SystemMetricsCollector stopped");
    }

    // ── Циклы ──────────────────────────────────────────────────────

    private async Task HostLoopAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(HostInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                CollectHostMetrics();
            }
        }
        catch (OperationCanceledException)
        {
            // нормальная остановка
        }
    }

    private async Task NetworkLoopAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(NetworkInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                CollectNetworkMetrics();
            }
        }
        catch (OperationCanceledException)
        {
            // нормальная остановка
        }
    }

    private async Task GpuLoopAsync(CancellationToken cancellationToken)
    {
        if (_gpuMonitor is null)
        {
            return;
        }

        var nextRediscover = DateTime.UtcNow + GpuRediscoverInterval;
        using var timer = new PeriodicTimer(GpuInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                if (DateTime.UtcNow >= nextRediscover)
                {
                    await TryRediscoverGpuAsync(cancellationToken).ConfigureAwait(false);
                    nextRediscover = DateTime.UtcNow + GpuRediscoverInterval;
                }

                try
                {
                    await SampleGpuAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    // Хэндлы могли протухнуть — пробуем переоткрыть адаптеры.
                    _logger.LogWarning(ex, "GPU sampling failed; re-discovering adapters");
                    if (await TryRediscoverGpuAsync(cancellationToken).ConfigureAwait(false))
                    {
                        nextRediscover = DateTime.UtcNow + GpuRediscoverInterval;
                        await TrySampleAfterRediscoverAsync(cancellationToken).ConfigureAwait(false);
                    }
                    else
                    {
                        nextRediscover = DateTime.UtcNow + GpuRediscoverBackoff;
                        _gpu = Array.Empty<GpuInfo>();
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // нормальная остановка
        }
    }

    // ── Сбор блоков ────────────────────────────────────────────────

    private void CollectHostMetrics()
    {
        try
        {
            _process.Refresh();

            var now = DateTime.UtcNow;

            var cpuDelta = _process.TotalProcessorTime - _lastCpuTime;
            var wallDelta = now - _lastCpuCheckTime;
            var processCpuPercent = wallDelta.TotalMilliseconds > 0
                ? cpuDelta.TotalMilliseconds / (wallDelta.TotalMilliseconds * Environment.ProcessorCount) * 100.0
                : 0.0;
            _lastCpuTime = _process.TotalProcessorTime;
            _lastCpuCheckTime = now;

            var machineCpuPercent = _machineCpu.Sample() ?? _cpu.UsagePercent;

            var gcInfo = GC.GetGCMemoryInfo();
            var machineTotal = gcInfo.TotalAvailableMemoryBytes;
            var machineUsed = gcInfo.MemoryLoadBytes;
            var machineAvailable = Math.Max(0, machineTotal - machineUsed);

            _cpu = new CpuMetrics
            {
                UsagePercent = Math.Round(machineCpuPercent, 1),
                ProcessorCount = Environment.ProcessorCount
            };

            _processMetrics = new ProcessMetrics
            {
                CpuUsagePercent = Math.Round(processCpuPercent, 1),
                WorkingSetBytes = _process.WorkingSet64,
                PrivateMemoryBytes = _process.PrivateMemorySize64,
                GcHeapBytes = gcInfo.HeapSizeBytes,
                GcManagedBytes = GC.GetTotalMemory(false),
                GcAllocatedBytes = GC.GetTotalAllocatedBytes(),
                ThreadCount = _process.Threads.Count,
                HandleCount = _process.HandleCount,
                UptimeSeconds = (now - _startTime).TotalSeconds
            };

            _memory = new MemoryMetrics
            {
                TotalBytes = machineTotal,
                UsedBytes = machineUsed,
                AvailableBytes = machineAvailable,
                UsagePercent = machineTotal > 0 ? Math.Round((double)machineUsed / machineTotal * 100.0, 1) : 0.0
            };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to collect host metrics");
        }
    }

    private void CollectNetworkMetrics()
    {
        try
        {
            _network = CollectNetwork(DateTime.UtcNow);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Network statistics collection failed");
        }
    }

    private async Task InitializeGpuAsync(CancellationToken cancellationToken)
    {
        try
        {
            var provider = GpuProviderSelector.TryCreate();
            if (provider is null)
            {
                _logger.LogInformation("GPU metrics are not supported on this platform");
                return;
            }

            _gpuMonitor = new GpuMonitor(provider);
            await _gpuMonitor.DiscoverAsync(cancellationToken).ConfigureAwait(false);
            _logger.LogInformation("GPU metrics provider: {Provider}", _gpuMonitor.ProviderName);
            await SampleGpuAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // остановка на старте
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "GPU metrics unavailable");
            _gpuMonitor?.Dispose();
            _gpuMonitor = null;
        }
    }

    private async Task SampleGpuAsync(CancellationToken cancellationToken)
    {
        if (_gpuMonitor is null)
        {
            return;
        }

        var snapshot = await _gpuMonitor.SampleAsync(cancellationToken).ConfigureAwait(false);
        _gpu = snapshot.Gpus;
    }

    private async Task TrySampleAfterRediscoverAsync(CancellationToken cancellationToken)
    {
        try
        {
            await SampleGpuAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // остановка
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "GPU sampling still failing after re-discovery");
            _gpu = Array.Empty<GpuInfo>();
        }
    }

    /// <summary>Переоткрыть адаптеры. true — успешно.</summary>
    private async Task<bool> TryRediscoverGpuAsync(CancellationToken cancellationToken)
    {
        if (_gpuMonitor is null)
        {
            return false;
        }

        try
        {
            await _gpuMonitor.DiscoverAsync(cancellationToken).ConfigureAwait(false);
            _logger.LogInformation("GPU adapters re-discovered");
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "GPU re-discovery failed");
            return false;
        }
    }

    // ── Сеть (без изменений по логике) ─────────────────────────────

    /// <summary>
    /// Посчитать сетевую нагрузку по каждому «живому» интерфейсу (без loopback/tunnel): дельта байт
    /// между опросами, приведённая к байт/с. Кросс-платформенно (Linux + Windows), без P/Invoke.
    /// Первый замер по интерфейсу — база (скорость 0). Проблемные интерфейсы пропускаются.
    /// </summary>
    private IReadOnlyList<NetworkMetrics> CollectNetwork(DateTime now)
    {
        var elapsed = (now - _lastNetCheckTime).TotalSeconds;
        var isFirstSample = _lastNetCheckTime == default;
        var result = new List<NetworkMetrics>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up)
                    continue;
                if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                    continue;

                IPInterfaceProperties properties;
                try
                {
                    properties = ni.GetIPProperties();
                }
                catch
                {
                    continue;
                }

                // Берём только настоящие интерфейсы с шлюзом по умолчанию
                var gateway = properties.GatewayAddresses
                    .Select(g => g.Address)
                    .FirstOrDefault(a => a is not null && !a.Equals(IPAddress.Any));
                if (gateway is null)
                    continue;

                long received, sent;
                try
                {
                    var stats = ni.GetIPStatistics();
                    received = stats.BytesReceived;
                    sent = stats.BytesSent;
                }
                catch
                {
                    // На части интерфейсов/в контейнерах статистика может быть недоступна — пропускаем.
                    continue;
                }

                var (ip, mask) = ReadPrimaryAddress(properties);

                seen.Add(ni.Name);

                double rxPerSec = 0, txPerSec = 0;
                if (!isFirstSample && elapsed > 0 && _lastNetCounters.TryGetValue(ni.Name, out var prev))
                {
                    // Дельта может быть отрицательной при сбросе счётчиков/перезапуске интерфейса — не показываем мусор.
                    var dRx = received - prev.Received;
                    var dTx = sent - prev.Sent;
                    rxPerSec = dRx >= 0 ? dRx / elapsed : 0;
                    txPerSec = dTx >= 0 ? dTx / elapsed : 0;
                }

                _lastNetCounters[ni.Name] = (received, sent);
                result.Add(new NetworkMetrics
                {
                    Name = ni.Name,
                    ReceivedBytesPerSec = Math.Round(rxPerSec, 1),
                    SentBytesPerSec = Math.Round(txPerSec, 1),
                    Ip = ip,
                    Mask = mask,
                    Gateway = gateway
                });
            }

            // Вычистить интерфейсы, исчезнувшие из системы, чтобы словарь не накапливал мусор.
            if (_lastNetCounters.Count != seen.Count)
            {
                var dead = _lastNetCounters.Keys.Where(k => !seen.Contains(k)).ToList();
                foreach (var key in dead)
                    _lastNetCounters.Remove(key);
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Network statistics collection failed");
            return Array.Empty<NetworkMetrics>();
        }

        _lastNetCheckTime = now;
        return result;
    }

    /// <summary>
    /// Выбрать основной сетевой адрес интерфейса (предпочтительно IPv4) и его маску.
    /// Для IPv4 маска точечная, для IPv6 — длина префикса.
    /// </summary>
    private static (IPAddress? Ip, string? Mask) ReadPrimaryAddress(IPInterfaceProperties properties)
    {
        UnicastIPAddressInformation? primary = null;
        foreach (var ua in properties.UnicastAddresses)
        {
            if (ua.Address.AddressFamily == AddressFamily.InterNetwork)
            {
                primary = ua; // IPv4 приоритетнее
                break;
            }
            primary ??= ua;
        }

        if (primary is null)
            return (null, null);

        string? mask = null;
        try
        {
            if (primary.Address.AddressFamily == AddressFamily.InterNetwork
                && primary.IPv4Mask is { } v4Mask && !v4Mask.Equals(IPAddress.Any))
            {
                mask = v4Mask.ToString();
            }
            else if (primary.Address.AddressFamily == AddressFamily.InterNetworkV6)
            {
                mask = $"/{primary.PrefixLength}";
            }
        }
        catch
        {
            // На части платформ свойства адреса могут кидать — маска не критична.
        }

        return (primary.Address, mask);
    }

    private static Core.Models.Telemetry.OperatingSystem GetOperatingSystem()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            return Core.Models.Telemetry.OperatingSystem.windows;
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            return Core.Models.Telemetry.OperatingSystem.linux;
        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            return Core.Models.Telemetry.OperatingSystem.macos;
        if (RuntimeInformation.IsOSPlatform(OSPlatform.FreeBSD))
            return Core.Models.Telemetry.OperatingSystem.freebsd;
        return Core.Models.Telemetry.OperatingSystem.unknown;
    }

    public override void Dispose()
    {
        _gpuMonitor?.Dispose();
        _process.Dispose();
        base.Dispose();
    }

    // ── Пустые блоки для старта — до первого сбора метрик ──────────

    private static OsMetrics EmptyOs() => new()
    {
        Description = string.Empty,
        Architecture = string.Empty
    };

    private static CpuMetrics EmptyCpu() => new()
    {
        UsagePercent = 0,
        ProcessorCount = Environment.ProcessorCount
    };

    private static ProcessMetrics EmptyProcess() => new()
    {
        CpuUsagePercent = 0,
        WorkingSetBytes = 0,
        PrivateMemoryBytes = 0,
        GcHeapBytes = 0,
        GcManagedBytes = 0,
        GcAllocatedBytes = 0,
        ThreadCount = 0,
        HandleCount = 0,
        UptimeSeconds = 0
    };

    private static MemoryMetrics EmptyMemory() => new()
    {
        TotalBytes = 0,
        UsedBytes = 0,
        AvailableBytes = 0,
        UsagePercent = 0
    };
}
