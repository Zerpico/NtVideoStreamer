using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Microsoft.Extensions.Options;
using NtStreamer.Core.Configuration;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Http.Services;

/// <summary>
/// Собирает готовые ссылки на потоки канала. Хостом берётся физический IPv4 машины,
/// а не localhost и не Host из запроса: ссылку копируют, чтобы открыть поток в VLC —
/// в том числе с соседнего компьютера, где localhost указывал бы сам на себя.
/// </summary>
internal sealed class StreamLinkFactory
{
    /// <summary>
    /// Перечисление сетевых интерфейсов стоит несколько миллисекунд, а ссылки нужны на
    /// каждый канал в списке. Кешируем адрес, но с истечением — чтобы смена сети
    /// (Wi-Fi ↔ Ethernet) подхватилась без перезапуска сервера.
    /// </summary>
    private static readonly TimeSpan HostCacheTtl = TimeSpan.FromSeconds(30);

    private readonly IOptions<ServerConfig> _config;
    private readonly Lock _sync = new();
    private string? _host;
    private long _hostExpiresAtMs;

    public StreamLinkFactory(IOptions<ServerConfig> config) => _config = config;

    /// <summary>
    /// Ссылки на все протоколы, по которым раздаётся канал. Сейчас это только RTSP;
    /// список — задел под RTMP/WebRTC, чтобы клиентам не пришлось менять контракт.
    /// </summary>
    public IReadOnlyList<StreamLinkResponse> CreateLinks(string channelPath)
    {
        var path = channelPath.Trim('/');
        var host = ResolveHost();

        return
        [
            new StreamLinkResponse
            {
                Protocol = "rtsp",
                Url = $"rtsp://{host}:{_config.Value.Rtsp.Port}/{path}"
            }
        ];
    }

    private string ResolveHost()
    {
        var now = Environment.TickCount64;
        lock (_sync)
        {
            if (_host != null && now < _hostExpiresAtMs)
                return _host;

            _host = FindPhysicalIpv4()?.ToString() ?? "localhost";
            _hostExpiresAtMs = now + (long)HostCacheTtl.TotalMilliseconds;
            return _host;
        }
    }

    /// <summary>
    /// Физический IPv4: поднятый интерфейс с назначенным шлюзом, не loopback и не туннель.
    /// Возвращает null, если такого нет (машина без сети) — тогда ссылка соберётся на localhost.
    /// </summary>
    private static IPAddress? FindPhysicalIpv4()
    {
        IPAddress? result = null;
        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.OperationalStatus != OperationalStatus.Up)
                continue;
            if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                continue;

            var properties = ni.GetIPProperties();
            var hasGateway = properties.GatewayAddresses
                .Any(g => g.Address != null && !g.Address.Equals(IPAddress.Any));
            if (!hasGateway)
                continue;

            foreach (var ip in properties.UnicastAddresses)
            {
                if (ip.Address.AddressFamily == AddressFamily.InterNetwork)
                    result = ip.Address;
            }
        }
        return result;
    }
}
