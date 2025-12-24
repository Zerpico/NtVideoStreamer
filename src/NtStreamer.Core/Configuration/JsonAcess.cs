using System.Text.Json.Serialization;

namespace NtStreamer.Core.Configuration;

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    GenerationMode = JsonSourceGenerationMode.Default)]
[JsonSerializable(typeof(ServerConfig))]
public partial class SerializationConfigContext : JsonSerializerContext
{
}