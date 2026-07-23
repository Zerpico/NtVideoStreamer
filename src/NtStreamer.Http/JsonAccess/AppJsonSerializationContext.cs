using System.Text.Json.Serialization;
using NtStreamer.Http.Requests;
using NtStreamer.Http.Responses;
using NtStreamer.Telemetry.Channels;

namespace NtStreamer.Http.JsonAccess;


[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(ServerInfo))]
[JsonSerializable(typeof(AddSourceRequest))]
[JsonSerializable(typeof(UpdateSourceRequest))]
[JsonSerializable(typeof(ChannelInfo))]
[JsonSerializable(typeof(List<ChannelInfo>))]
[JsonSerializable(typeof(TrackInfo))]
[JsonSerializable(typeof(VideoTrackInfo))]
[JsonSerializable(typeof(AudioTrackInfo))]
[JsonSerializable(typeof(GenericTrackInfo))]
[JsonSerializable(typeof(SourceConfigInfo))]
[JsonSerializable(typeof(FileSourceConfigInfo))]
[JsonSerializable(typeof(GeneratorSourceConfigInfo))]
[JsonSerializable(typeof(ServerMetrics))]
[JsonSerializable(typeof(ChannelMetrics))]
[JsonSerializable(typeof(List<ChannelMetrics>))]
internal partial class AppJsonSerializerContext : JsonSerializerContext
{
}
