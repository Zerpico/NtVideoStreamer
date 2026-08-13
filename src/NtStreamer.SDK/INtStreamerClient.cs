using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.SDK;

public interface INtStreamerClient
{
    Task<ServerInfoResponse> GetServerInfoAsync(CancellationToken ct = default);

    Task<IReadOnlyList<ChannelInfoResponse>> GetChannelsAsync(CancellationToken ct = default);
    Task<ChannelInfoResponse?> GetChannelAsync(string path, CancellationToken ct = default);
    Task<ChannelInfoResponse> AddSourceAsync(SourceConfig request, CancellationToken ct = default);
    Task<ChannelInfoResponse?> UpdateSourceAsync(string path, SourceConfig request, CancellationToken ct = default);
    Task<bool> EnableChannelAsync(string path, CancellationToken ct = default);
    Task<bool> DisableChannelAsync(string path, CancellationToken ct = default);
    Task<bool> RemoveSourceAsync(string path, CancellationToken ct = default);

    Task<ServerMetricsResponse> GetServerMetricsAsync(CancellationToken ct = default);
    Task<ChannelMetricsResponse?> GetChannelMetricsAsync(string path, CancellationToken ct = default);
    Task<SystemMetricsResponse> GetSystemMetricsAsync(CancellationToken ct = default);

    Task<IReadOnlyList<UploadFileResponse>> GetStorageFilesAsync(CancellationToken ct = default);
    Task<UploadFileResponse?> GetStorageFileAsync(Guid id, CancellationToken ct = default);
    Task<bool> DeleteStorageFileAsync(Guid id, CancellationToken ct = default);
}
