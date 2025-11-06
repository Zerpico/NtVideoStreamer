using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using NtStreamer.Core.Configuration;
using System.Text;
using System.Text.Json;

namespace NtStreamer.App.Configuration;

public class CustomJsonConfigurationSource<TConfigModel> : IConfigurationSource where TConfigModel : class, new()
{
    public IFileProvider? FileProvider { get; set; }

    public string? Path { get; set; }
    public IAppConfigurationControlProvider<TConfigModel>? UpdaterProvider { get; set; }
    public bool IsCreateDefault { get; set; }

    public IConfigurationProvider Build(IConfigurationBuilder builder)
    {
        EnsureDefaults(builder);
        return new CustomJsonConfigurationProvider<TConfigModel>(this);
    }

    public void EnsureDefaults(IConfigurationBuilder builder)
    {
        FileProvider ??= builder.GetFileProvider();
    }

    public void ResolveFileProvider()
    {
        if (FileProvider == null &&
            !string.IsNullOrEmpty(Path) &&
            System.IO.Path.IsPathRooted(Path))
        {
            string? directory = System.IO.Path.GetDirectoryName(Path);
            string pathToFile = System.IO.Path.GetFileName(Path);
            while (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                pathToFile = System.IO.Path.Combine(System.IO.Path.GetFileName(directory), pathToFile);
                directory = System.IO.Path.GetDirectoryName(directory);
            }
            if (Directory.Exists(directory))
            {
                FileProvider = new PhysicalFileProvider(directory);
                Path = pathToFile;
            }
        }
    }
}


internal class CustomJsonConfigurationProvider<TConfigModel> : ConfigurationProvider, IDisposable where TConfigModel : class, new()
{
    private CustomJsonConfigurationSource<TConfigModel> Source { get; }

    public CustomJsonConfigurationProvider(CustomJsonConfigurationSource<TConfigModel> source)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(source.UpdaterProvider);
        Source = source;
        Source.UpdaterProvider.OnUpdated += OnConfigUpdated;
    }

    private void OnConfigUpdated(object? sender, TConfigModel newConfig)
    {
        JsonElement jsonElement = JsonSerializer.SerializeToElement<TConfigModel>(newConfig);
        Data = CustomJsonConfigurationParser.Parse(jsonElement);
        OnReload();
    }

    public override void Load()
    {
        IFileInfo? file = Source.FileProvider?.GetFileInfo(Source.Path ?? string.Empty);
        if (file == null || !file.Exists)
        {
            if (Source.IsCreateDefault)
            {
                if (Source.UpdaterProvider != null)
                {
                    var directoryName = Path.GetDirectoryName(file?.PhysicalPath);
                    if (!string.IsNullOrEmpty(directoryName) && !Directory.Exists(directoryName))
                    {
                        Directory.CreateDirectory(directoryName);
                    }
                    Source.UpdaterProvider.CreateDefault();
                    OnReload();
                }
                return;
            }

            var error = new StringBuilder($"The configuration file '{Source.Path}' was not found and is not optional.");
            if (!string.IsNullOrEmpty(file?.PhysicalPath))
            {
                error.Append($"The expected physical path was '{file.PhysicalPath}'.");
            }
            throw new FileNotFoundException(error.ToString());
        }

        static Stream OpenRead(IFileInfo fileInfo)
        {
            if (fileInfo.PhysicalPath != null)
            {
                return new FileStream(
                    fileInfo.PhysicalPath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite,
                    bufferSize: 1,
                    FileOptions.SequentialScan);
            }

            return fileInfo.CreateReadStream();
        }

        using Stream stream = OpenRead(file);
        try
        {
            Load(stream);
        }
        catch (Exception ex)
        {
            throw new InvalidDataException($"Failed to load configuration from file '{file.PhysicalPath}'.", ex);
        }
        OnReload();
    }


    /// <summary> Loads this provider's data from a stream. </summary>
    private void Load(Stream stream)
    {
        try
        {
            Data = CustomJsonConfigurationParser.Parse(stream);
        }
        catch (JsonException e)
        {
            throw new FormatException("Could not parse the JSON file.", e);
        }
    }

    public void Dispose()
    {
        // TODO release managed resources here
    }
}