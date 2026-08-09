using System.Text.Json;
using System.Text.Json.Serialization;
using NtStreamer.SDK.Models.Requests;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.SDK.Serialization;

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(ServerInfoResponse))]
[JsonSerializable(typeof(AddSourceRequest))]
[JsonSerializable(typeof(AddFileSourceRequest))]
[JsonSerializable(typeof(AddGeneratorSourceRequest))]
[JsonSerializable(typeof(UpdateSourceRequest))]
[JsonSerializable(typeof(UpdateFileSourceRequest))]
[JsonSerializable(typeof(UpdateGeneratorSourceRequest))]
[JsonSerializable(typeof(ChannelInfoResponse))]
[JsonSerializable(typeof(List<ChannelInfoResponse>))]
[JsonSerializable(typeof(StreamLinkResponse))]
[JsonSerializable(typeof(TrackInfoResponse))]
[JsonSerializable(typeof(VideoTrackInfoResponse))]
[JsonSerializable(typeof(AudioTrackInfoResponse))]
[JsonSerializable(typeof(GenericTrackInfoResponse))]
[JsonSerializable(typeof(SourceConfigInfoResponse))]
[JsonSerializable(typeof(FileSourceConfigInfoResponse))]
[JsonSerializable(typeof(GeneratorSourceConfigInfoResponse))]
[JsonSerializable(typeof(ServerMetricsResponse))]
[JsonSerializable(typeof(ChannelMetricsResponse))]
[JsonSerializable(typeof(List<ChannelMetricsResponse>))]
[JsonSerializable(typeof(TrackMetricsResponse))]
[JsonSerializable(typeof(SubscriberMetricsResponse))]
[JsonSerializable(typeof(SystemMetricsResponse))]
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
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        options.TypeInfoResolverChain.Insert(0, NtStreamerJsonContext.Default);
    }
}
