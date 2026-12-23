using System.Text.Json;

namespace NtStreamer.SDK.Problems;

/// <summary>Одно нарушение валидации запроса. <see cref="Field"/> — путь JSON/параметра, не подпись UI.</summary>
public sealed record ProblemViolation(
    string? Field,
    string Code,
    string? Message = null,
    Dictionary<string, JsonElement>? Params = null);
