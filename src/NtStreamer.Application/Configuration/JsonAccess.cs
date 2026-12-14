using System.Text.Json.Serialization;
using NtStreamer.Core.Configuration;

namespace NtStreamer.Application.Configuration;

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    GenerationMode = JsonSourceGenerationMode.Default)]
[JsonSerializable(typeof(ServerConfig))]
[JsonSerializable(typeof(CommonConfig))]
[JsonSerializable(typeof(HttpConfig))]
[JsonSerializable(typeof(RtspConfig))]
[JsonSerializable(typeof(RtmpConfig))]
[JsonSerializable(typeof(StorageConfig))]
[JsonSerializable(typeof(TranscodingConfig))]
[JsonSerializable(typeof(AudioTranscodeConfig))]
[JsonSerializable(typeof(FilterConfig))]
public partial class SerializationConfigContext : JsonSerializerContext
{
}
