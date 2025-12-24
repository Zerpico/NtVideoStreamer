using System.Text.Json.Serialization;
using NtStreamer.Http.Responses;

namespace NtStreamer.Http.JsonAccess;


[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(ServerInfo))]
internal partial class AppJsonSerializerContext : JsonSerializerContext
{
}