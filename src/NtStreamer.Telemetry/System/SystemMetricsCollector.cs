using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace NtStreamer.Telemetry.System;

public class SystemMetricsCollector : ISystemMetricsCollector, IHostedService, IDisposable
{
    private readonly ILogger<SystemMetricsCollector> _logger;
    private readonly TimeSpan _interval;
    private Timer? _timer;
    private readonly Process _process;
    private TimeSpan _lastCpuTime;
    private DateTime _lastCheckTime;
    private DateTime _lastNetCheckTime;

    // Прошлые счётчики байт по каждому интерфейсу (имя → (rx, tx)) — для расчёта скорости приёма/отправки.
    private readonly Dictionary<string, (long Received, long Sent)> _lastNetCounters = new(StringComparer.Ordinal);

    private volatile SystemMetricsSnapshot _snapshot = Empty();
    private readonly DateTime _startTime;

    public SystemMetricsCollector(ILogger<SystemMetricsCollector> logger)
    {
        _logger = logger;
        _interval = TimeSpan.FromSeconds(2);
        _process = Process.GetCurrentProcess();
        _lastCpuTime = _process.TotalProcessorTime;
        _lastCheckTime = DateTime.UtcNow;
        _startTime = _process.StartTime.ToUniversalTime();

        // Сразу снимаем базу сетевых счётчиков, чтобы первый же тик дал корректную скорость,
        // а не 0 из-за отсутствия предыдущего замера.
        CollectNetwork(DateTime.UtcNow);
    }

    public SystemMetricsSnapshot GetCurrentSnapshot() => _snapshot;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        CollectMetrics();
        _timer = new Timer(_ => CollectMetrics(), null, _interval, _interval);
        _logger.LogInformation("SystemMetricsCollector started with interval {Interval}s", _interval.TotalSeconds);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _timer?.Change(Timeout.Infinite, 0);
        _logger.LogInformation("SystemMetricsCollector stopping");
        return Task.CompletedTask;
    }

    private void CollectMetrics()
    {
        try
        {
            _process.Refresh();

            var now = DateTime.UtcNow;
            var cpuTimeDelta = _process.TotalProcessorTime - _lastCpuTime;
            var wallTimeDelta = now - _lastCheckTime;
            var cpuPercent = wallTimeDelta.TotalMilliseconds > 0
                ? cpuTimeDelta.TotalMilliseconds / (wallTimeDelta.TotalMilliseconds * Environment.ProcessorCount) * 100.0
                : 0.0;
            _lastCpuTime = _process.TotalProcessorTime;
            _lastCheckTime = now;

            var network = CollectNetwork(now);

            var gcInfo = GC.GetGCMemoryInfo();

            _snapshot = new SystemMetricsSnapshot
            {
                Os = new OsMetrics
                {
                    Description = RuntimeInformation.OSDescription,
                    Type = GetOperatingSystem(),
                    Architecture = RuntimeInformation.ProcessArchitecture.ToString(),
                    UptimeSeconds = (now - _startTime).TotalSeconds
                },
                Cpu = new CpuMetrics
                {
                    UsagePercent = Math.Round(cpuPercent, 1),
                    ProcessorCount = Environment.ProcessorCount
                },
                Memory = new MemoryMetrics
                {
                    WorkingSetBytes = _process.WorkingSet64,
                    GcHeapBytes = gcInfo.HeapSizeBytes,
                    GcManagedBytes = GC.GetTotalMemory(false),
                    GcAllocatedBytes = GC.GetTotalAllocatedBytes(),
                    MachineTotalBytes = gcInfo.TotalAvailableMemoryBytes,
                    MachineUsedBytes = gcInfo.MemoryLoadBytes
                },
                Network = network
            };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to collect system metrics");
        }
    }

    static Core.Models.Telemetry.OperatingSystem GetOperatingSystem()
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

    public void Dispose()
    {
        _timer?.Dispose();
        _process.Dispose();
    }

    /// <summary>Пустой снимок для старта — до первого сбора метрик.</summary>
    private static SystemMetricsSnapshot Empty() => new()
    {
        Os = new OsMetrics { Description = string.Empty, Architecture = string.Empty, UptimeSeconds = 0 },
        Cpu = new CpuMetrics { UsagePercent = 0, ProcessorCount = Environment.ProcessorCount },
        Memory = new MemoryMetrics
        {
            WorkingSetBytes = 0,
            GcHeapBytes = 0,
            GcManagedBytes = 0,
            GcAllocatedBytes = 0,
            MachineTotalBytes = 0,
            MachineUsedBytes = 0
        },
        Network = Array.Empty<NetworkMetrics>()
    };
}
