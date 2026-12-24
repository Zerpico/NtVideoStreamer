using System.Text.Json;
using System.Text.Json.Serialization;

namespace NtStreamer.SDK.Problems;

/// <summary>
/// Ответ сервера в формате RFC 9457 ProblemDetails с расширениями NtStreamer:
/// стабильным <see cref="Code"/>, идентификатором для логов и структурированными нарушениями.
/// </summary>
public sealed class ProblemResponse
{
    public int? Status { get; set; }
    public string? Title { get; set; }
    public string? Detail { get; set; }
    public string? Type { get; set; }
    public string? Instance { get; set; }
    public string? Code { get; set; }
    public string? TraceId { get; set; }
    public Dictionary<string, string[]>? Errors { get; set; }
    public List<ProblemViolation>? Violations { get; set; }

    /// <summary>Дополнительные поля ProblemDetails (maxBytes, filename и т. п.).</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}
