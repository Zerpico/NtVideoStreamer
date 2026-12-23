using System.Net;

namespace NtStreamer.SDK;

/// <summary>Стабильные машинные коды ошибок API (ProblemDetails.extensions.code).</summary>
public static class ApiErrorCodes
{
    public const string DemoMode = "demo_mode";
}

/// <summary>Ответ API с ошибкой в формате ProblemDetails.</summary>
public sealed class NtStreamerApiException : HttpRequestException
{
    public NtStreamerApiException(string message, HttpStatusCode statusCode, string? errorCode)
        : base(message, inner: null, statusCode)
    {
        ErrorCode = errorCode;
    }

    public string? ErrorCode { get; }

    public bool IsDemoMode => StatusCode == HttpStatusCode.Forbidden && ErrorCode == ApiErrorCodes.DemoMode;
}
