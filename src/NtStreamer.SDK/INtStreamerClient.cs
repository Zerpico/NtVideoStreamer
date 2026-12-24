using NtStreamer.SDK.Clients;
using NtStreamer.SDK.Realtime;

namespace NtStreamer.SDK;

public interface INtStreamerClient
{
    ChannelsClient Channels { get; }

    StorageClient Storage { get; }

    DevicesClient Devices { get; }

    MetricsClient Metrics { get; }

    ServerClient Server { get; }

    RealtimeClient Realtime { get; }
}
