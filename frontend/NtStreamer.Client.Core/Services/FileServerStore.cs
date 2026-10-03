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
            using var stream = File.OpenRead(FilePath);
            return JsonSerializer.Deserialize(stream, ServerJsonContext.Default.ServerInfoArray) ?? [];
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException or JsonException)
        {
            return [];
        }
    }

    public void Save(IReadOnlyList<ServerInfo> servers)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        using var stream = File.Create(FilePath);
        JsonSerializer.Serialize(stream, servers.ToArray(), ServerJsonContext.Default.ServerInfoArray);
    }
}

[JsonSerializable(typeof(ServerInfo[]))]
[JsonSourceGenerationOptions(WriteIndented = true)]
internal sealed partial class ServerJsonContext : JsonSerializerContext;
