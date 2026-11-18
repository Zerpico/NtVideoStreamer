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
        await _semaphoreSlim.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await WriteAtomicallyAsync(newConfig, cancellationToken).ConfigureAwait(false);
            Publish(newConfig);
        }
        catch (OperationCanceledException)
        {
            throw;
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

    public void Save(TConfigModel newConfig, bool notifyOfChange = true)
    {
        _semaphoreSlim.Wait();
        try
        {
            WriteAtomically(newConfig);

            _current = newConfig;
            if (notifyOfChange)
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

    private void Publish(TConfigModel newConfig)
    {
        _current = newConfig;
        RaiseUpdatedEvent(newConfig);
    }

    private async Task WriteAtomicallyAsync(TConfigModel config, CancellationToken cancellationToken)
    {
        var tempPath = PrepareTempPath(out var jsonData, config);
        try
        {
            await using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write,
                             FileShare.None, 4096, FileOptions.Asynchronous))
            {
                await stream.WriteAsync(jsonData, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            File.Move(tempPath, _sourceConfigPath, overwrite: true);
        }
        catch
        {
            TryDelete(tempPath);
            throw;
        }
    }

    private void WriteAtomically(TConfigModel config)
    {
        var tempPath = PrepareTempPath(out var jsonData, config);
        try
        {
            File.WriteAllBytes(tempPath, jsonData);
            File.Move(tempPath, _sourceConfigPath, overwrite: true);
        }
        catch
        {
            TryDelete(tempPath);
            throw;
        }
    }

    private string PrepareTempPath(out byte[] jsonData, TConfigModel config)
    {
        var directory = Path.GetDirectoryName(_sourceConfigPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        jsonData = JsonSerializer.SerializeToUtf8Bytes(config, _jsonOptions);
        return _sourceConfigPath + ".tmp";
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch
        {
            // Временный файл не критичен: перезапишется при следующем сохранении.
        }
    }

    private void RaiseUpdatedEvent(TConfigModel newConfig) => OnUpdated?.Invoke(this, newConfig);
}
