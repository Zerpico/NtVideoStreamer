using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace NtStreamer.Http.Services;

/// <summary>
/// Определяем публичный host сервера для абсолютных ссылок на потоки (RTSP и т.п.).
/// Берём физический IPv4 машины, а не localhost и не Host из запроса: ссылку копируют,
/// чтобы открыть поток в VLC, в том числе с соседней машины, где localhost указывал бы на себя.
/// </summary>
internal sealed class PublicHostResolver
{
    // Перебор сетевых интерфейсов стоит несколько миллисекунд, а host нужен на каждый
    // канал в списке. Кешируем адрес с истечением: смена сети (Wi-Fi/Ethernet)
    // подхватится без перезапуска сервера.
    private static readonly TimeSpan HostCacheTtl = TimeSpan.FromSeconds(30);

    private readonly Lock _sync = new();
    private string? _host;
    private long _hostExpiresAtMs;

    /// <summary>Публичный host для абсолютных URL способов доставки.</summary>
    public string ResolvePublicHost() => ResolveHost();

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
    /// Физический IPv4: поднятый интерфейс со шлюзом, не loopback и не туннель.
    /// null - сети нет, тогда ссылка соберётся на localhost.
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
