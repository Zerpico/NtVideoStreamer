using NtStreamer.Frontend.Models;
using System.Net.Http.Json;

namespace NtStreamer.Frontend.Api;

public interface IServerInfoApi
{
    Task<ServerInfo?> GetServerInfoAsync();
}

public class ServerInfoApi : IServerInfoApi
{
    private readonly HttpClient _httpClient;
    private readonly IConfiguration _configuration;

    public ServerInfoApi(HttpClient httpClient, IConfiguration configuration)
    {
        _httpClient = httpClient;
        _configuration = configuration;

        // Устанавливаем BaseAddress в зависимости от среды
        var baseUrl = _configuration["ApiBaseUrl"];
        if (!string.IsNullOrEmpty(baseUrl))
        {
            _httpClient.BaseAddress = new Uri(baseUrl);
        }
        // Если BaseUrl не указан в конфиге (в продакшене), 
        // используется относительный путь от текущего домена
    }

    public async Task<ServerInfo?> GetServerInfoAsync()
    {
        try
        {
            return await _httpClient.GetFromJsonAsync<ServerInfo>("/api/v1/server");
        }
        catch (HttpRequestException ex)
        {
            Console.WriteLine($"Ошибка при запросе к API: {ex.Message}");
            return null;
        }
    }
}

