using LinqToDB;
using LinqToDB.Async;
using LinqToDB.Data;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Models;
using NtStreamer.Infrastructure.Contracts;
using NtStreamer.Infrastructure.Models;
using NtStreamer.Infrastructure.Persistence;
using NtStreamer.Infrastructure.Serialization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NtStreamer.Infrastructure.Services;

public sealed class MediaFileStorageRepository : IFileStorageRepository
{
    private const int BufferSize = 64 * 1024;

    private static readonly JsonSerializerOptions _storageJsonOptions = new(JsonSerializerOptions.Default)
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReferenceHandler = ReferenceHandler.IgnoreCycles,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        TypeInfoResolver = StoredMediaJsonContext.Default
    };

    private readonly MediaIndexDbContext db;
    private readonly IOptions<StorageConfig> _options;
    private readonly ILogger<MediaFileStorageRepository> _logger;
    private readonly SemaphoreSlim _initLock = new(1, 1);
    private bool _initialized;

    public MediaFileStorageRepository(IOptions<StorageConfig> options, MediaIndexDbContext db,
        ILogger<MediaFileStorageRepository> logger)
    {
        _options = options;
        _logger = logger;
        this.db = db;
        Directory.CreateDirectory(GetAbsoluteFilePath(options.Value.RootPath));
    }

    public async Task<StoredFileInfo> UploadAsync(
        string filename,
        Stream content,
        MediaFileInfo info,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);

        await EnsureInitializedAsync(cancellationToken);

        var filepath = Path.Combine(_options.Value.RootPath, Path.GetFileName(Path.GetRandomFileName()));

        var tmpPath = GetAbsoluteFilePath(filepath + ".tmp");
        var sha256 = string.Empty;
        long length = 0;

        using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
        {
            try
            {
                await using (var fileStream = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None,
                                 BufferSize, FileOptions.Asynchronous))
                {
                    var buffer = new byte[BufferSize];
                    while (true)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var read = await content.ReadAsync(buffer, cancellationToken);
                        if (read == 0)
                        {
                            break;
                        }

                        await fileStream.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                        hash.AppendData(buffer, 0, read);
                        length += read;
                    }
                }

                sha256 = Convert.ToHexString(hash.GetHashAndReset());
                File.Move(tmpPath, GetAbsoluteFilePath(filepath), true);
            }
            catch
            {
                TryDeleteFile(tmpPath);
                throw;
            }
        }

        StoredMediaInfo mediaInfo = StoredMediaInfoMapper.ToStored(info);
        var jsonMetadata = JsonSerializer.Serialize(mediaInfo, _storageJsonOptions);
        var record = new FileRecord
        {
            Id = Guid.NewGuid(),
            Filename = filename,
            Filepath = filepath,
            MimeType = GetMimeType(filename),
            Length = length,
            UploadDate = DateTime.UtcNow,
            Sha256 = sha256,
            MetadataJson = jsonMetadata
        };

        await db.InsertOrReplaceAsync(record, token: cancellationToken);

        var thumbnail = info.Thumbnail is { Length: > 0 } ? info.Thumbnail : null;
        if (thumbnail != null)
        {
            await db.InsertOrReplaceAsync(
                new FileThumbnailRecord
                {
                    FileId = record.Id, Content = thumbnail, ContentType = "image/jpeg", CreatedAt = DateTime.UtcNow
                }, token: cancellationToken);
        }

        return ToStoredInfo(record) with { Thumbnail = thumbnail };
    }

    public async Task<Stream> DownloadAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);

        FileRecord? record = await db.Files.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (record == null)
        {
            throw new KeyNotFoundException($"File '{id}' not found");
        }

        var absolutePath = GetAbsoluteFilePath(record.Filepath);
        if (!File.Exists(absolutePath))
        {
            throw new FileNotFoundException($"File '{id}' not found on disk", absolutePath);
        }

        return new FileStream(absolutePath, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize,
            FileOptions.Asynchronous);
    }

    public async Task<StoredFileInfo?> GetInfoAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);

        FileRecord? record = await db.Files.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        return record == null ? null : ToStoredInfo(record);
    }

    public async Task<IReadOnlyList<StoredFileInfo>> GetFilesAsync(CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);

        List<FileRecord> records = await db.Files.ToListAsync(cancellationToken);
        return records.Select(ToStoredInfo).ToList();
    }

    public async Task<byte[]?> GetThumbnailAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);

        FileThumbnailRecord? record = await db.Thumbnails.FirstOrDefaultAsync(x => x.FileId == id, cancellationToken);
        return record?.Content;
    }

    public async Task<string> GetPhysicalPathAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);

        FileRecord? record = await db.Files.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (record == null)
        {
            throw new KeyNotFoundException($"File '{id}' not found");
        }

        return GetAbsoluteFilePath(record.Filepath);
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);

        FileRecord? record = await db.Files.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (record == null)
        {
            return false;
        }

        await db.Files.Where(x => x.Id == id).DeleteAsync(cancellationToken);
        await db.Thumbnails.Where(x => x.FileId == id).DeleteAsync(cancellationToken);
        TryDeleteFile(GetAbsoluteFilePath(record.Filepath));
        return true;
    }

    private async Task EnsureInitializedAsync(CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref _initialized))
        {
            return;
        }

        await _initLock.WaitAsync(cancellationToken);
        try
        {
            if (_initialized)
            {
                return;
            }

            db.Execute("PRAGMA journal_mode=WAL;");
            db.CreateTable<FileRecord>(tableOptions: TableOptions.CheckExistence);
            db.CreateTable<FileThumbnailRecord>(tableOptions: TableOptions.CheckExistence);

            Volatile.Write(ref _initialized, true);
        }
        finally
        {
            _initLock.Release();
        }
    }

    private StoredFileInfo ToStoredInfo(FileRecord record)
    {
        StoredMediaInfo? mediaInfo =
            JsonSerializer.Deserialize<StoredMediaInfo>(record.MetadataJson, _storageJsonOptions);
        return new StoredFileInfo(
            record.Id,
            record.Filename,
            record.MimeType,
            record.Length,
            record.UploadDate,
            mediaInfo);
    }

    private static string GetAbsoluteFilePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            path = AppContext.BaseDirectory;
        }
        else if (!Path.IsPathRooted(path))
        {
            path = Path.Combine(AppContext.BaseDirectory, path);
        }

        return Path.GetFullPath(path);
    }

    private static string GetMimeType(string filename)
    {
        var ext = Path.GetExtension(filename).TrimStart('.').ToLowerInvariant();
        return ext switch
        {
            "mp4" or "m4a" => "video/mp4",
            "mkv" => "video/x-matroska",
            "webm" => "video/webm",
            "mov" => "video/quicktime",
            "avi" => "video/x-msvideo",
            "flv" => "video/x-flv",
            "ts" => "video/mp2t",
            "mp3" => "audio/mpeg",
            "aac" => "audio/aac",
            "wav" => "audio/wav",
            "ogg" => "audio/ogg",
            "flac" => "audio/flac",
            "jpg" or "jpeg" => "image/jpeg",
            "png" => "image/png",
            "gif" => "image/gif",
            "webp" => "image/webp",
            _ => "application/octet-stream"
        };
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
