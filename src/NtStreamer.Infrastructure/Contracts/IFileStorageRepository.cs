using NtStreamer.Core.Models;
using NtStreamer.Infrastructure.Models;

namespace NtStreamer.Infrastructure.Contracts;

public interface IFileStorageRepository
{
  Task<StoredFileInfo> UploadAsync(string filename, Stream content, MediaFileInfo info, CancellationToken cancellationToken = default);

  Task<Stream> DownloadAsync(Guid id, CancellationToken cancellationToken = default);

  Task<StoredFileInfo?> GetInfoAsync(Guid id, CancellationToken cancellationToken = default);

  /// <summary>JPEG-превью файла, либо null, если его нет</summary>
  Task<byte[]?> GetThumbnailAsync(Guid id, CancellationToken cancellationToken = default);

  Task<IReadOnlyList<StoredFileInfo>> GetFilesAsync(CancellationToken cancellationToken = default);

  /// <summary>
  /// Страница перечня файлов в том же порядке, что и <see cref="GetFilesAsync"/>, но окном:
  /// <paramref name="limit"/> записей, начиная с <paramref name="offset"/>.
  /// </summary>
  /// <remarks>
  /// Порядок детерминированный (<c>upload_date DESC, id ASC</c>) - это контракт между сервером и
  /// клиентским пагинатором, а не деталь реализации. Границы значений нормализует вызывающий:
  /// здесь <paramref name="limit"/> должен быть не меньше 1, а <paramref name="offset"/> - не меньше 0.
  /// </remarks>
  Task<StoredFilePage> GetFilesPageAsync(int limit, int offset, CancellationToken cancellationToken = default);

  /// <summary>Поиск по имени файла без учёта регистра с постраничным результатом.</summary>
  Task<StoredFilePage> SearchFilesPageAsync(string search, int limit, int offset, CancellationToken cancellationToken = default);

  Task<string> GetPhysicalPathAsync(Guid id, CancellationToken cancellationToken = default);

  Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default);
}
