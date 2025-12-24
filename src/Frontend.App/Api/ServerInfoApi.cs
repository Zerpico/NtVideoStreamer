using NtStreamer.Frontend.Models;
using NtStreamer.Frontend.Services;
using System.Net.Http;
using System.Net.Http.Json;

namespace NtStreamer.Frontend.Api;

public interface IServerInfoApi
{
    Task<ServerInfo?> GetServerInfoAsync();
}

public class ServerInfoApi : IServerInfoApi
{
    private readonly HttpClient _httpClient;
    private readonly INotificationService _notificationService;
    private readonly ILogger<IServerInfoApi> _logger;

    public ServerInfoApi(HttpClient httpClient, INotificationService notificationService, ILogger<IServerInfoApi> logger)
    {
        _httpClient = httpClient;
        _notificationService = notificationService;
        _logger = logger;
    }

    public async Task<ServerInfo?> GetServerInfoAsync()
    {
        try
        {
            return await _httpClient.GetFromJsonAsync<ServerInfo>("/api/v1/server");
        }
        catch (Exception ex)
        {
            await HandleExceptionAsync(ex);
            return null;
        }
    }

    private async Task HandleExceptionAsync(Exception ex)
    {
        // Логируем ошибку
        _logger.LogError(ex, "Ошибка при выполнении запроса к API");

        // Показываем уведомление
        await Task.Run(() => _notificationService.ShowException(ex));

        // Для отладки можно также вывести в консоль
        Console.WriteLine($"API Error: {ex.GetType().Name} - {ex.Message}");
    }
}

