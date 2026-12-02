using LinqToDB;
using LinqToDB.Async;
using LinqToDB.Data;
using LinqToDB.Mapping;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Models;
using NtStreamer.Infrastructure.Contracts;
using NtStreamer.Infrastructure.Models;
using NtStreamer.Infrastructure.Persistence;
using NtStreamer.Infrastructure.Serialization;
using System.Buffers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NtStreamer.Infrastructure.Services;

public sealed class MediaFileStorageRepository : IFileStorageRepository
{
    private const int BufferSize = 64 * 1024;

    /// <summary>Имя индекса под страничную выборку перечня файлов (<see cref="EnsurePaginationIndex"/>).</summary>
    private const string PaginationIndexName = "idx_files_upload_date";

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

    // Флаг экземпляра: статический с instance-семафором давал гонку инициализации.
    private int _initialized;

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

        var maxUpload = _options.Value.EffectiveMaxUploadBytes;
        var maxTotal = _options.Value.MaxTotalBytes;
        var expected = content.CanSeek ? Math.Max(0, content.Length - content.Position) : 0;

        if (expected > maxUpload)
            throw new StorageLimitExceededException($"Файл больше допустимого размера ({expected} > {maxUpload} байт).");

        long totalBytes = 0;
        if (maxTotal > 0)
        {
            totalBytes = await db.Files.SumAsync(x => (long?)x.Length, cancellationToken).ConfigureAwait(false) ?? 0;
            if (expected > 0 && totalBytes + expected > maxTotal)
                throw new StorageLimitExceededException($"Хранилище заполнено: {totalBytes + expected} > {maxTotal} байт.");
        }

        var filepath = Path.GetFileName(Path.GetRandomFileName());
        var absolutePath = Path.Combine(GetStorageRoot(), filepath);
        var tmpPath = absolutePath + ".tmp";
        var sha256 = string.Empty;
        long length = 0;

        using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
        {
            try
            {
                await using (var fileStream = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None,
                                 BufferSize, FileOptions.Asynchronous))
                {
                    var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
                    try
                    {
                        while (true)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            var read = await content.ReadAsync(buffer.AsMemory(0, BufferSize), cancellationToken);
                            if (read == 0)
                                break;

                            length += read;
                            if (length > maxUpload)
                                throw new StorageLimitExceededException($"Файл больше допустимого размера ({maxUpload} байт).");
                            if (maxTotal > 0 && totalBytes + length > maxTotal)
                                throw new StorageLimitExceededException($"Превышена квота хранилища ({maxTotal} байт).");

                            await fileStream.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                            hash.AppendData(buffer, 0, read);
                        }
                    }
                    finally
                    {
                        ArrayPool<byte>.Shared.Return(buffer);
                    }
                }

                sha256 = Convert.ToHexString(hash.GetHashAndReset());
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
        var thumbnail = info.Thumbnail is { Length: > 0 } ? info.Thumbnail : null;

        File.Move(tmpPath, absolutePath, overwrite: true);

        await db.InsertOrReplaceAsync(record, token: cancellationToken);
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

        var absolutePath = GetExistingFilePathForRecord(record);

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

        List<FileRecord> records = await OrderedFiles().ToListAsync(cancellationToken);
        return records.Select(ToStoredInfo).ToList();
    }

    /// <inheritdoc />
    public async Task<StoredFilePage> GetFilesPageAsync(int limit, int offset,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);

        await EnsureInitializedAsync(cancellationToken);

        // Счётчик берётся до выборки окна: между двумя запросами кто-то может что-то догрузит, и тогда
        // окно окажется «из будущего» по отношению к числу. Разница в одну запись для пагинации
        // безвредна, а обратный порядок (сначала счётчик) показал бы пустую страницу при непустом хранилище.
        var totalCount = await db.Files.CountAsync(cancellationToken);

        // Тот самый порядок, что закреплён индексом и что отдаёт v1-список: окна стыкуются с полным
        // перечнем, потому что идут одним и тем же запросом.
        List<FileRecord> records = await OrderedFiles()
            .Skip(offset)
            .Take(limit)
            .ToListAsync(cancellationToken);

        return new StoredFilePage(records.Select(ToStoredInfo).ToList(), totalCount);
    }

    public async Task<StoredFilePage> SearchFilesPageAsync(string search, int limit, int offset,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(search);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        await EnsureInitializedAsync(cancellationToken);

        // Filename-only projection keeps the full scan bounded even for a large library; metadata JSON
        // and thumbnails are loaded only for the requested result page. OrdinalIgnoreCase also handles
        // non-ASCII filenames consistently, unlike SQLite's ASCII-only NOCASE collation.
        var names = await OrderedFiles()
            .Select(x => new { x.Id, x.Filename })
            .ToListAsync(cancellationToken);
        var matchingIds = names
            .Where(x => x.Filename.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase))
            .Select(x => x.Id)
            .ToArray();
        var totalCount = matchingIds.Length;
        var pageIds = matchingIds.Skip(offset).Take(limit).ToArray();
        if (pageIds.Length == 0)
            return new StoredFilePage([], totalCount);

        var records = await db.Files.Where(x => pageIds.Contains(x.Id)).ToListAsync(cancellationToken);
        var byId = records.ToDictionary(x => x.Id);
        return new StoredFilePage(pageIds.Where(byId.ContainsKey).Select(id => ToStoredInfo(byId[id])).ToList(), totalCount);
    }

    /// <summary>
    /// Единственный источник порядка перечня: <c>upload_date DESC</c>, затем <c>id ASC</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// v1-список и v2-страницы идут через этот метод, а не переписывают сортировку каждая на своём
    /// месте: контракт между ними («страницы стыкуются с полным перечнем») держится на совпадении
    /// запросов, а два одинаковых вызова разъезжаются при первой же правке.
    /// </para>
    /// <para>
    /// <c>Id</c> разбирает равенство дат: записанные одной партией файлы имеют одинаковый
    /// <c>upload_date</c>, и без второго ключа страницы сдвигались бы между запросами.
    /// </para>
    /// </remarks>
    private IOrderedQueryable<FileRecord> OrderedFiles()
    {
        return db.Files.OrderByDescending(x => x.UploadDate).ThenBy(x => x.Id);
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

        return GetExistingFilePathForRecord(record);
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);

        FileRecord? record = await db.Files.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (record == null)
        {
            return false;
        }

        var absolutePath = FindFilePathForRecord(record.Filepath);

        // Сначала диск, потом БД: если файл сейчас играет, File.Delete бросит IOException
        // и запись останется (HTTP-слой отдаст 409).
        if (absolutePath != null)
            File.Delete(absolutePath);

        await db.Files.Where(x => x.Id == id).DeleteAsync(cancellationToken);
        await db.Thumbnails.Where(x => x.FileId == id).DeleteAsync(cancellationToken);
        return true;
    }

    private async Task EnsureInitializedAsync(CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref _initialized) != 0)
        {
            return;
        }

        await _initLock.WaitAsync(cancellationToken);
        try
        {
            if (Volatile.Read(ref _initialized) != 0)
            {
                return;
            }

            db.Execute("PRAGMA journal_mode=WAL;");
            db.CreateTable<FileRecord>(tableOptions: TableOptions.CheckExistence);
            db.CreateTable<FileThumbnailRecord>(tableOptions: TableOptions.CheckExistence);
            EnsurePaginationIndex();

            Volatile.Write(ref _initialized, 1);
        }
        finally
        {
            _initLock.Release();
        }
    }

    /// <summary>
    /// Индекс под страничную выборку: ровно тот порядок, в котором отдаётся окно
    /// (<c>upload_date DESC, id ASC</c>). Идемпотентен, поэтому попадает в существующую базу бесплатно.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Имена таблицы и колонок берутся из маппинга, а не пишутся буквальными строками: <c>CreateTable</c>
    /// выше создаёт таблицу по тому же маппингу, и рассинхрон проявился бы только в рантайме, на первом
    /// же запросе страницами.
    /// </para>
    /// <para>
    /// Чтение маппинга - внутри <c>try</c>, а не перед ним: <see cref="MappedColumnName"/> бросает
    /// <see cref="InvalidOperationException"/> на рассогласованном маппинге, и вне защиты оно уронило бы
    /// всю инициализацию - то есть отняло бы загрузку и скачивание, ради чего <c>catch</c> и написан.
    /// </para>
    /// </remarks>
    private void EnsurePaginationIndex()
    {
        try
        {
            EntityDescriptor entity = db.MappingSchema.GetEntityDescriptor(typeof(FileRecord));
            var table = db.GetTable<FileRecord>().TableName;
            var dateColumn = MappedColumnName(entity, nameof(FileRecord.UploadDate));
            var idColumn = MappedColumnName(entity, nameof(FileRecord.Id));

            db.Execute($"""
                        CREATE INDEX IF NOT EXISTS "{PaginationIndexName}"
                        ON "{table}" ("{dateColumn}" DESC, "{idColumn}" ASC);
                        """);
        }
        catch (Exception e)
        {
            // Индекс ускоряет страницу, но не является условием работы хранилища: падение инициализации
            // отняло бы и загрузку, и скачивание ради одного только ORDER BY.
            _logger.LogWarning(e, "Индекс {Index} не создан - постраничная выборка идёт без ускорения",
                PaginationIndexName);
        }
    }

    private static string MappedColumnName(EntityDescriptor entity, string memberName)
    {
        return entity.Columns.FirstOrDefault(x => x.MemberName == memberName)?.ColumnName
               ?? throw new InvalidOperationException(
                   $"{nameof(FileRecord)}.{memberName} не отображается ни на одну колонку.");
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

    private string GetExistingFilePathForRecord(FileRecord record)
    {
        return FindFilePathForRecord(record.Filepath)
               ?? throw new FileNotFoundException(
                   $"Файл '{record.Id}' ('{record.Filename}') не найден в хранилище '{GetStorageRoot()}'.",
                   record.Filepath);
    }

    /// <summary>
    /// Ищет файл записи БД внутри корня хранилища: сначала <c>RootPath + Filepath</c>, затем
    /// <c>RootPath + имя файла</c>. Второй вариант нужен для старых записей, где в <c>Filepath</c>
    /// сохранён прежний <c>RootPath</c> (например, <c>media/xxx</c>), а корень с тех пор сменился.
    /// Пути за пределами корня не рассматриваются.
    /// </summary>
    private string? FindFilePathForRecord(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var root = GetStorageRoot();
        var rootPrefix = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                         + Path.DirectorySeparatorChar;

        foreach (var candidate in new[] { path, Path.GetFileName(path) })
        {
            if (string.IsNullOrEmpty(candidate))
            {
                continue;
            }

            var fullPath = Path.GetFullPath(Path.Combine(root, candidate));
            if (fullPath.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase) && File.Exists(fullPath))
            {
                return fullPath;
            }
        }

        return null;
    }

    private string GetStorageRoot() => GetAbsoluteFilePath(_options.Value.RootPath);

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
