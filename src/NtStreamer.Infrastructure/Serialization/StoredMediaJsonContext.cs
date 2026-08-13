using System.Text.Json.Serialization;
using NtStreamer.Infrastructure.Models;

namespace NtStreamer.Infrastructure.Serialization;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    GenerationMode = JsonSourceGenerationMode.Default)]
[JsonSerializable(typeof(StoredMediaInfo))]
[JsonSerializable(typeof(StoredMediaStreamInfo))]
[JsonSerializable(typeof(StoredVideoStreamInfo))]
[JsonSerializable(typeof(StoredAudioStreamInfo))]
public partial class StoredMediaJsonContext : JsonSerializerContext
{
}
