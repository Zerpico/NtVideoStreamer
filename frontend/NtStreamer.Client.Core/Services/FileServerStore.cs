using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Core.Models;

namespace NtStreamer.Client.Core.Services;

/// <summary>Keeps the server list in a JSON file in the local app data folder (Desktop, Android, iOS).</summary>
public sealed class FileServerStore : IServerStore
{
    private const string FileName = "servers.json";

    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppInfo.DataFolderName, FileName);

    public bool IsFixed => false;

    public IReadOnlyList<ServerInfo> Load()
    {
        try
        {
            return Read(FilePath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            try
            {
                return Read(FilePath + ".bak");
            }
            catch
            {
                return [];
            }
        }
    }

    private static IReadOnlyList<ServerInfo> Read(string path)
    {
        using var stream = File.OpenRead(path);
        return JsonSerializer.Deserialize(stream, ServerJsonContext.Default.ServerInfoArray) ?? [];
    }

    public void Save(IReadOnlyList<ServerInfo> servers)
    {
        var directory = Path.GetDirectoryName(FilePath)!;
        Directory.CreateDirectory(directory);

        var tempPath = FilePath + ".tmp";
        try
        {
            // Пишем рядом и подменяем атомарно: падение/нехватка места не оставят пустой servers.json
            using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, servers.ToArray(), ServerJsonContext.Default.ServerInfoArray);
                stream.Flush(flushToDisk: true);
            }

            if (File.Exists(FilePath))
                File.Copy(FilePath, FilePath + ".bak", overwrite: true);

            File.Move(tempPath, FilePath, overwrite: true);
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
}

[JsonSerializable(typeof(ServerInfo[]))]
[JsonSourceGenerationOptions(WriteIndented = true)]
internal sealed partial class ServerJsonContext : JsonSerializerContext;
