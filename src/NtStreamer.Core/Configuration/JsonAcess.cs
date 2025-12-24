using System.Text.Json.Serialization;

namespace NtStreamer.Core.Configuration;

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    GenerationMode = JsonSourceGenerationMode.Default)]
[JsonSerializable(typeof(ServerConfig))]
[JsonSerializable(typeof(HttpConfig))]
[JsonSerializable(typeof(RtspConfig))]
[JsonSerializable(typeof(CommonConfig))]
[JsonSerializable(typeof(LogLevelConfig))]
public partial class SerializationConfigContext : JsonSerializerContext
{
}