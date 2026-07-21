using System.Text.Json;
using NtStreamer.Core.Configuration;

namespace NtStreamer.Application.Configuration;

public class AppConfigurationProvider<TConfigModel> : IAppConfigurationControlProvider<TConfigModel>
    where TConfigModel : class, new()
{
    private readonly string _sourceConfigPath;
    private readonly SemaphoreSlim _semaphoreSlim = new(1, 1);
    private readonly JsonSerializerOptions _jsonOptions;
    private volatile TConfigModel _current;

    public event EventHandler<TConfigModel>? OnUpdated;

    public TConfigModel Current => _current;

    public AppConfigurationProvider(string sourceConfigPath, JsonSerializerOptions jsonOptions)
    {
        _sourceConfigPath = sourceConfigPath;
        _jsonOptions = jsonOptions;

        _current = File.Exists(_sourceConfigPath)
            ? JsonSerializer.Deserialize<TConfigModel>(File.ReadAllText(_sourceConfigPath), _jsonOptions)
              ?? new TConfigModel()
            : new TConfigModel();

        NormalizeIfNeeded();
    }

    private void NormalizeIfNeeded()
    {
        if (_current is ServerConfig serverConfig)
        {
            serverConfig.NormalizePaths();
        }
    }

    public void CreateDefault()
    {
        var newConfig = new TConfigModel();
        if (newConfig is ICreatableConfig<TConfigModel> creatable)
            Save(creatable.CreateDefault());
        else
            Save(new TConfigModel());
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
            _current = newConfig;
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
            _current = newConfig;
            if (notifyOfChange) RaiseUpdatedEvent(newConfig);
        }
    }

    private void RaiseUpdatedEvent(TConfigModel newConfig) => OnUpdated?.Invoke(this, newConfig);
}