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
[JsonSerializable(typeof(StorageConfig))]
public partial class SerializationConfigContext : JsonSerializerContext
{
}
