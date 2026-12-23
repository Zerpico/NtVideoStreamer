using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using NtStreamer.Core.Access;
using NtStreamer.SDK;

namespace NtStreamer.Http;

/// <summary>
/// В демо-режиме запрещает все изменяющие HTTP-запросы до чтения тела и выполнения обработчика.
/// Исключение — транспорт SignalR: он использует POST для согласования и обмена сообщениями,
/// а изменяющие методы самих хабов отсутствуют и дополнительно защищены на уровне команд.
/// </summary>
internal sealed class DemoModeWriteGuardMiddleware
{
    private const string HubsPathPrefix = "/hubs";
    private readonly RequestDelegate _next;

    public DemoModeWriteGuardMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public Task InvokeAsync(HttpContext context, IServerAccessPolicy accessPolicy)
    {
        if (accessPolicy.IsDemoMode && IsForbidden(context.Request))
            return DemoModeProblem.Create(context).ExecuteAsync(context);

        return _next(context);
    }

    private static bool IsForbidden(HttpRequest request)
    {
        if (HttpMethods.IsGet(request.Method)
            || HttpMethods.IsHead(request.Method)
            || HttpMethods.IsOptions(request.Method))
            return false;

        return !request.Path.StartsWithSegments(HubsPathPrefix, StringComparison.OrdinalIgnoreCase);
    }
}

internal static class DemoModeProblem
{
    public const string Title = "Требуется лицензия";
    public const string Detail = "Недоступно в демо-режиме.";

    public static IResult Create(HttpContext context) =>
        Results.Problem(
            title: Title,
            detail: Detail,
            statusCode: StatusCodes.Status403Forbidden,
            extensions: new Dictionary<string, object?>
            {
                ["code"] = ApiErrorCodes.DemoMode,
                ["traceId"] = Activity.Current?.Id ?? context.TraceIdentifier
            });
}
