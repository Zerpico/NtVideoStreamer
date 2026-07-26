using System.Text.Json;
using System.Text.Json.Serialization;
using NtStreamer.WebRtc.Signaling;

namespace NtStreamer.WebRtc.Serialization;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(SignalingMessageBase))]
public partial class WebRtcJsonContext : JsonSerializerContext
{
}
