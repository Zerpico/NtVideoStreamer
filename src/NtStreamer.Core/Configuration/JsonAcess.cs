using System.Text.Json.Serialization;

namespace NtStreamer.Core.Configuration;

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    GenerationMode = JsonSourceGenerationMode.Default)]
[JsonSerializable(typeof(ServerConfig))]
[JsonSerializable(typeof(CommonConfig))]
[JsonSerializable(typeof(HttpConfig))]
[JsonSerializable(typeof(RtspConfig))]
public partial class SerializationConfigContext : JsonSerializerContext
{
}