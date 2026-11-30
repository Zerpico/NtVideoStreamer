using System.Text.Json;
using System.Text.Json.Serialization;

namespace NtStreamer.Client.Shared.Servers;

/// <summary>
/// Список серверов в <c>servers.json</c> в каталоге данных приложения
/// (Photino: <c>%LocalAppData%/NtStreamer</c>, MAUI: <c>FileSystem.AppDataDirectory</c>).
/// Формат совпадает со старым Avalonia-клиентом, поэтому его список подхватывается как есть.
/// </summary>
public sealed class FileServerStore(string directory) : IServerStore
{
    private const string FileName = "servers.json";

    private readonly string _filePath = Path.Combine(directory, FileName);

    public bool IsFixed => false;

    public IReadOnlyList<ServerInfo> Load()
    {
        try
        {
            return Read(_filePath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            try
            {
                return Read(_filePath + ".bak");
            }
            catch
            {
                return [];
            }
        }
    }

    public void Save(IReadOnlyList<ServerInfo> servers)
    {
        Directory.CreateDirectory(directory);

        var tempPath = _filePath + ".tmp";
        try
        {
            // Пишем рядом и подменяем: падение или нехватка места не оставят пустой servers.json
            using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, servers.ToArray(), ServerJsonContext.Default.ServerInfoArray);
                stream.Flush(flushToDisk: true);
            }

            if (File.Exists(_filePath))
                File.Copy(_filePath, _filePath + ".bak", overwrite: true);

            File.Move(tempPath, _filePath, overwrite: true);
        }
        catch
        {
            try
            {
                File.Delete(tempPath);
            }
            catch
            {
                // ignored
            }

            throw;
        }
    }

    private static IReadOnlyList<ServerInfo> Read(string path)
    {
        if (!File.Exists(path))
            return [];

        using var stream = File.OpenRead(path);
        return JsonSerializer.Deserialize(stream, ServerJsonContext.Default.ServerInfoArray) ?? [];
    }
}

[JsonSerializable(typeof(ServerInfo[]))]
[JsonSourceGenerationOptions(WriteIndented = true, PropertyNameCaseInsensitive = true)]
internal sealed partial class ServerJsonContext : JsonSerializerContext;
