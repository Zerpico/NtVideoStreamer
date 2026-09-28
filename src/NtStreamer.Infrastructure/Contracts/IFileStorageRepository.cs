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

  Task<string> GetPhysicalPathAsync(Guid id, CancellationToken cancellationToken = default);

  Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default);
}
