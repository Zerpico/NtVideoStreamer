using System.Text.Json;
using Microsoft.Extensions.Options;
using NtStreamer.SDK.Clients;
using NtStreamer.SDK.Realtime;
using NtStreamer.SDK.Serialization;

namespace NtStreamer.SDK;

/// <summary>
/// Фасад клиента сервера. REST-запросы разбиты по разделам API, realtime - отдельный раздел.
/// </summary>
public class NtStreamerClient : INtStreamerClient, IDisposable
{
    public NtStreamerClient(HttpClient httpClient, IOptions<JsonSerializerOptions>? jsonOptions)
    {
        // Правила (enum-строки и пр.) регистрирует AddNtStreamerClient; фолбэк - на случай
        // ручного создания клиента вне DI.
        var options = jsonOptions?.Value ?? NtStreamerJsonOptions.Create();
        var api = new ApiHttpClient(httpClient, options);

        Channels = new ChannelsClient(api);
        Storage = new StorageClient(api);
        Devices = new DevicesClient(api);
        Metrics = new MetricsClient(api);
        Server = new ServerClient(api);
        Realtime = new RealtimeClient(httpClient.BaseAddress
            ?? throw new InvalidOperationException("HttpClient.BaseAddress is required for realtime."));
    }

    public ChannelsClient Channels { get; }

    public StorageClient Storage { get; }

    public DevicesClient Devices { get; }

    public MetricsClient Metrics { get; }

    public ServerClient Server { get; }

    /// <summary>Realtime-уведомления этого сервера: REST и события - один и тот же вход.</summary>
    public RealtimeClient Realtime { get; }

    public void Dispose() => Realtime.Dispose();
}
