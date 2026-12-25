using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace NtStreamer.Http.Services;

/// <summary>Временная сессия пошаговой загрузки файла.</summary>
internal sealed class ChunkedUploadSession(Guid id, string filename, string tempPath)
{
    public Guid Id { get; } = id;
    public string Filename { get; } = filename;
    public string TempPath { get; } = tempPath;
    public SemaphoreSlim Gate { get; } = new(1, 1);
    public long Length { get; set; }
}

/// <summary>
/// Хранилище незавершённых пошаговых загрузок. Куски файла дописываются во временный
/// файл на диске; после завершения он передаётся в обычный пайплайн медиахранилища.
/// </summary>
internal sealed class ChunkedUploadStore
{
    private static readonly TimeSpan StaleAfter = TimeSpan.FromHours(24);

    private readonly ConcurrentDictionary<Guid, ChunkedUploadSession> _sessions = new();
    private readonly string _rootPath;
    private readonly ILogger<ChunkedUploadStore> _logger;

    public ChunkedUploadStore(ILogger<ChunkedUploadStore> logger)
    {
        _logger = logger;
        _rootPath = Path.Combine(Path.GetTempPath(), "NtStreamer", "uploads");
        Directory.CreateDirectory(_rootPath);
        CleanupStaleFiles();
    }

    public ChunkedUploadSession Create(string filename)
    {
        var id = Guid.NewGuid();
        var path = Path.Combine(_rootPath, $"{id:N}.tmp");
        using (new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
        }

        var session = new ChunkedUploadSession(id, filename, path);
        _sessions[id] = session;
        return session;
    }

    public ChunkedUploadSession? Find(Guid id) =>
        _sessions.TryGetValue(id, out var session) ? session : null;

    public void Remove(Guid id)
    {
        if (_sessions.TryRemove(id, out var session))
            TryDelete(session.TempPath);
    }

    private void CleanupStaleFiles()
    {
        try
        {
            var cutoff = DateTime.UtcNow - StaleAfter;
            foreach (var file in Directory.EnumerateFiles(_rootPath, "*.tmp"))
            {
                if (File.GetLastWriteTimeUtc(file) < cutoff)
                    TryDelete(file);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Не удалось очистить старые временные файлы загрузок");
        }
    }

    private void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Не удалось удалить временный файл загрузки {Path}", path);
        }
    }
}
