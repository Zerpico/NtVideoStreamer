using System.Net.Http.Json;
using System.Text.Json;
using NtStreamer.SDK.Problems;

namespace NtStreamer.SDK.Clients;

/// <summary>
/// Общая HTTP-обвязка REST-клиента: отправка запросов, чтение JSON и разбор ProblemDetails.
/// </summary>
internal sealed class ApiHttpClient(HttpClient httpClient, JsonSerializerOptions jsonOptions)
{
    public HttpClient Http { get; } = httpClient;

    public JsonSerializerOptions JsonOptions { get; } = jsonOptions;

    public Task<HttpResponseMessage> GetAsync(string route, CancellationToken ct) =>
        Http.GetAsync(route, ct);

    public Task<HttpResponseMessage> PostJsonAsync<T>(string route, T request, CancellationToken ct) =>
        Http.PostAsJsonAsync(route, request, JsonOptions, ct);

    public Task<HttpResponseMessage> PutJsonAsync<T>(string route, T request, CancellationToken ct) =>
        Http.PutAsJsonAsync(route, request, JsonOptions, ct);

    public Task<HttpResponseMessage> PatchAsync(string route, CancellationToken ct) =>
        Http.PatchAsync(route, null, ct);

    public Task<HttpResponseMessage> DeleteAsync(string route, CancellationToken ct) =>
        Http.DeleteAsync(route, ct);

    public Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
        Http.SendAsync(request, ct);

    public Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        HttpCompletionOption completionOption,
        CancellationToken ct) =>
        Http.SendAsync(request, completionOption, ct);

    public async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken ct) =>
        await response.Content.ReadFromJsonAsync<T>(JsonOptions, ct)
        ?? throw new InvalidOperationException("Empty response");

    public Task<T?> ReadOptionalAsync<T>(HttpResponseMessage response, CancellationToken ct)
        where T : class =>
        response.Content.ReadFromJsonAsync<T>(JsonOptions, ct);

    /// <summary>
    /// Не <c>EnsureSuccessStatusCode</c>, а с чтением тела ответа: сервер отдаёт ошибки
    /// в едином ProblemDetails, и клиент должен сохранить код и нарушения полей.
    /// </summary>
    public async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode)
            return;

        ProblemResponse? problem = null;
        try
        {
            problem = await response.Content.ReadFromJsonAsync<ProblemResponse>(JsonOptions, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            // Тело - не ProblemDetails (например, HTML от прокси или старый сервер): оставляем null.
        }

        throw NtStreamerApiException.FromResponse(response.StatusCode, problem);
    }
}
