using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;

namespace NtStreamer.Core.Configuration;

public class AppConfigurationProvider<TConfigModel> : IAppConfigurationControlProvider<TConfigModel> where TConfigModel : class, new()
{
    private readonly string _sourceConfigPath;
    
    private readonly SemaphoreSlim _semaphoreSlim = new(1, 1);

    private readonly JsonSerializerOptions _options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public event EventHandler<TConfigModel>? OnUpdated;

    public AppConfigurationProvider(string sourceConfigPath)
    {
        _sourceConfigPath = sourceConfigPath;
    }

    public void CreateDefault()
    {
        var newConfig = new TConfigModel();
        if (newConfig is IServerConfig<TConfigModel> serverConfig)
            Save(serverConfig.CreateDefault());
        else Save(new TConfigModel());
    }

    public async Task SaveAsync(TConfigModel newConfig, CancellationToken cancellationToken)
    {
        try
        {
            await _semaphoreSlim.WaitAsync(cancellationToken);
            await using var stream = File.Create(_sourceConfigPath);
            var jsonData = JsonSerializer.SerializeToUtf8Bytes(newConfig, _options);
            await stream.WriteAsync(jsonData, cancellationToken);
            await stream.FlushAsync(cancellationToken);

            RaiseUpdatedEvent(newConfig);
        }
        catch (Exception ex)
        {
            throw new Exception($"Failed save configuration to file '{_sourceConfigPath}'.", ex);
        }
        finally
        {
            _semaphoreSlim.Release();
        }
    }

    public void Save(TConfigModel newConfig)
    {
        try
        {
            _semaphoreSlim.Wait();
            using var stream = File.Create(_sourceConfigPath);
            var jsonData = JsonSerializer.SerializeToUtf8Bytes(newConfig, _options);
            stream.Write(jsonData);
            stream.Flush();

            RaiseUpdatedEvent(newConfig);
        }
        catch (Exception ex)
        {
            throw new Exception($"Failed save configuration to file '{_sourceConfigPath}'.", ex);
        }
        finally
        {
            _semaphoreSlim.Release();
        }
    }

    /// <summary> Вызывает событие обновления конфигурации. </summary>
    private void RaiseUpdatedEvent(TConfigModel newConfig)
    {
        OnUpdated?.Invoke(this, newConfig);
    }
}