namespace NtStreamer.Client.Shared.Servers;

/// <summary>
/// Сообщает о результате каждого обычного API-запроса сервера. Ответ означает, что сервер
/// доступен; отсутствие ответа запускает отдельную проверку, не меняя состояние напрямую.
/// </summary>
internal sealed class ServerAvailabilityHandler(ServerAvailability availability) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        try
        {
            var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
            availability.ReportResponse(response.StatusCode);
            return response;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Пользователь ушёл со страницы или отменил операцию - это не недоступность сервера.
            throw;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException)
        {
            // Сюда попадает и таймаут HttpClient, и обрыв соединения.
            availability.ReportTransportFailure();
            throw;
        }
    }
}
