using System.Text.Json;

namespace NtStreamer.Core.Configuration;

public class AppConfigurationProvider<TConfigModel> : IAppConfigurationControlProvider<TConfigModel>
 where TConfigModel : class, new()
{
    private readonly string _sourceConfigPath;

    private readonly SemaphoreSlim _semaphoreSlim = new(1, 1);

    private readonly JsonSerializerOptions _jsonOptions;

    public event EventHandler<TConfigModel>? OnUpdated;

    public AppConfigurationProvider(string sourceConfigPath, JsonSerializerOptions jsonOptions)
    {
        _sourceConfigPath = sourceConfigPath;
        _jsonOptions = jsonOptions;
    }

    public void CreateDefault()
    {
        var newConfig = new TConfigModel();
        if (newConfig is ICreatableConfig<TConfigModel> serverConfig)
            Save(serverConfig.CreateDefault());
        else Save(new TConfigModel());
    }

    public async Task SaveAsync(TConfigModel newConfig, CancellationToken cancellationToken)
    {
        try
        {
            await _semaphoreSlim.WaitAsync(cancellationToken);
            await using var stream = File.Create(_sourceConfigPath);
            var jsonData = JsonSerializer.SerializeToUtf8Bytes(newConfig, _jsonOptions);
            await stream.WriteAsync(jsonData, cancellationToken);
            await stream.FlushAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            throw new Exception($"Failed save configuration to file '{_sourceConfigPath}'.", ex);
        }
        finally
        {
            _semaphoreSlim.Release();
            RaiseUpdatedEvent(newConfig);
        }
    }

    public void Save(TConfigModel newConfig, bool notifyOfChange = true)
    {
        try
        {
            _semaphoreSlim.Wait();
            using var stream = File.Create(_sourceConfigPath);
            var jsonData = JsonSerializer.SerializeToUtf8Bytes(newConfig, _jsonOptions);
            stream.Write(jsonData);
            stream.Flush();
        }
        catch (Exception ex)
        {
            throw new Exception($"Failed save configuration to file '{_sourceConfigPath}'.", ex);
        }
        finally
        {
            _semaphoreSlim.Release();
            if (notifyOfChange)
                RaiseUpdatedEvent(newConfig);
        }
    }

    /// <summary> Вызывает событие обновления конфигурации. </summary>
    private void RaiseUpdatedEvent(TConfigModel newConfig)
    {
        OnUpdated?.Invoke(this, newConfig);
    }
}