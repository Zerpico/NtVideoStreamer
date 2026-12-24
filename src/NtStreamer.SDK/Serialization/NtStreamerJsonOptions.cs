using System.Text.Json;
using System.Text.Json.Serialization;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Requests;
using NtStreamer.SDK.Models.Responses;
using NtStreamer.SDK.Problems;
using NtStreamer.SDK.Realtime;

namespace NtStreamer.SDK.Serialization;

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(ServerInfoResponse))]
[JsonSerializable(typeof(SourceConfig))]
[JsonSerializable(typeof(FileSourceConfig))]
[JsonSerializable(typeof(GeneratorSourceConfig))]
[JsonSerializable(typeof(DeviceSourceConfig))]
[JsonSerializable(typeof(ChannelInfoResponse))]
[JsonSerializable(typeof(List<ChannelInfoResponse>))]
[JsonSerializable(typeof(IReadOnlyList<ChannelInfoResponse>))]
[JsonSerializable(typeof(ChannelChangedEvent))]
[JsonSerializable(typeof(ChannelChangeKind))]
[JsonSerializable(typeof(SystemMetricsSubscriptionRequest))]
[JsonSerializable(typeof(ChannelsSummarySubscriptionRequest))]
[JsonSerializable(typeof(ChannelDetailSubscriptionRequest))]
[JsonSerializable(typeof(MetricsSubscriptionAck))]
[JsonSerializable(typeof(MetricsUpdate<ChannelsSummaryResponse>))]
[JsonSerializable(typeof(MetricsUpdate<SystemMetricsResponse>))]
[JsonSerializable(typeof(ChannelDetailMetricsUpdate))]
[JsonSerializable(typeof(ChannelsSummaryResponse))]
[JsonSerializable(typeof(ChannelMetricsSummaryResponse))]
[JsonSerializable(typeof(MsePlaybackStatusResponse))]
[JsonSerializable(typeof(PlaybackOptionsResponse))]
[JsonSerializable(typeof(PlaybackOptionResponse))]
[JsonSerializable(typeof(PlaybackTrackResponse))]
[JsonSerializable(typeof(IReadOnlyList<PlaybackTrackResponse>))]
[JsonSerializable(typeof(CodecType))]
[JsonSerializable(typeof(MediaType))]
[JsonSerializable(typeof(StreamContainer))]
[JsonSerializable(typeof(StreamTransport))]
[JsonSerializable(typeof(IReadOnlyList<CodecType>))]
[JsonSerializable(typeof(ServerEndpointsResponse))]
[JsonSerializable(typeof(ServerEndpointsRequest))]
[JsonSerializable(typeof(ServerProtocolRequest))]
[JsonSerializable(typeof(ServerProtocolResponse))]
[JsonSerializable(typeof(TrackInfoResponse))]
[JsonSerializable(typeof(VideoTrackInfoResponse))]
[JsonSerializable(typeof(AudioTrackInfoResponse))]
[JsonSerializable(typeof(GenericTrackInfoResponse))]
[JsonSerializable(typeof(ServerMetricsResponse))]
[JsonSerializable(typeof(ChannelMetricsResponse))]
[JsonSerializable(typeof(List<ChannelMetricsResponse>))]
[JsonSerializable(typeof(TrackMetricsResponse))]
[JsonSerializable(typeof(VideoTrackMetricsResponse))]
[JsonSerializable(typeof(AudioTrackMetricsResponse))]
[JsonSerializable(typeof(GenericTrackMetricsResponse))]
[JsonSerializable(typeof(StageMetricsResponse))]
[JsonSerializable(typeof(MetricsStage))]
[JsonSerializable(typeof(SubscriberMetricsResponse))]
[JsonSerializable(typeof(SystemMetricsResponse))]
[JsonSerializable(typeof(OsMetricsResponse))]
[JsonSerializable(typeof(CpuMetricsResponse))]
[JsonSerializable(typeof(ProcessMetricsResponse))]
[JsonSerializable(typeof(MemoryMetricsResponse))]
[JsonSerializable(typeof(NetworkMetricsResponse))]
[JsonSerializable(typeof(IReadOnlyList<NetworkMetricsResponse>))]
[JsonSerializable(typeof(GpuMetricsResponse))]
[JsonSerializable(typeof(GpuEngineUsageResponse))]
[JsonSerializable(typeof(GpuEngine))]
[JsonSerializable(typeof(IReadOnlyList<GpuMetricsResponse>))]
[JsonSerializable(typeof(IReadOnlyList<GpuEngineUsageResponse>))]
[JsonSerializable(typeof(UploadFileResponse))]
[JsonSerializable(typeof(List<UploadFileResponse>))]
[JsonSerializable(typeof(IReadOnlyList<UploadFileResponse>))]
[JsonSerializable(typeof(StorageFilePageResponse))]
[JsonSerializable(typeof(MediaInfoResponse))]
[JsonSerializable(typeof(MediaStreamInfoResponse))]
[JsonSerializable(typeof(VideoStreamInfoResponse))]
[JsonSerializable(typeof(AudioStreamInfoResponse))]
[JsonSerializable(typeof(GenericStreamInfoResponse))]
[JsonSerializable(typeof(ProblemResponse))]
[JsonSerializable(typeof(ProblemViolation))]
[JsonSerializable(typeof(List<ProblemViolation>))]
[JsonSerializable(typeof(CaptureDeviceType))]
[JsonSerializable(typeof(CaptureBackend))]
[JsonSerializable(typeof(VideoFormatKind))]
[JsonSerializable(typeof(PixelFormat))]
[JsonSerializable(typeof(CaptureDeviceResponse))]
[JsonSerializable(typeof(List<CaptureDeviceResponse>))]
[JsonSerializable(typeof(IReadOnlyList<CaptureDeviceResponse>))]
[JsonSerializable(typeof(CaptureDeviceDetailsResponse))]
[JsonSerializable(typeof(DeviceCapabilityResponse))]
[JsonSerializable(typeof(VideoCapabilityResponse))]
[JsonSerializable(typeof(AudioCapabilityResponse))]
public partial class NtStreamerJsonContext : JsonSerializerContext
{
}

public static class NtStreamerJsonOptions
{
    public static JsonSerializerOptions Create()
    {
        JsonSerializerOptions options = new(JsonSerializerDefaults.Web);
        Configure(options);
        return options;
    }

    public static void Configure(JsonSerializerOptions options)
    {
        options.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        options.PropertyNameCaseInsensitive = true;
        options.ReferenceHandler = ReferenceHandler.IgnoreCycles;
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower));

        // if (!options.TypeInfoResolverChain.Contains(NtStreamerJsonContext.Default))
        options.TypeInfoResolverChain.Insert(0, NtStreamerJsonContext.Default);
    }
}
