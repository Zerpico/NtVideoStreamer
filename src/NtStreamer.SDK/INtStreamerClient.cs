using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Requests;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.SDK;

public interface INtStreamerClient
{
    Task<ServerInfoResponse> GetServerInfoAsync(CancellationToken ct = default);

    /// <summary>
    /// Сетевые точки входа сервера (host + протоколы/порты); нужны, чтобы собрать абсолютный
    /// адрес потока из относительного пути способа воспроизведения.
    /// </summary>
    Task<ServerEndpointsResponse> GetServerEndpointsAsync(CancellationToken ct = default);
    Task<ServerEndpointsResponse> ChangeServerEndpointsAsync(ServerEndpointsRequest request, CancellationToken ct = default);

    Task<IReadOnlyList<ChannelInfoResponse>> GetChannelsAsync(CancellationToken ct = default);
    Task<ChannelInfoResponse?> GetChannelAsync(string path, CancellationToken ct = default);

    /// <summary>
    /// Способы воспроизведения канала (транспорт/контейнер/URL/кодеки); клиент выбирает
    /// подходящий по своим возможностям.
    /// </summary>
    Task<PlaybackOptionsResponse?> GetPlaybackOptionsAsync(string path, CancellationToken ct = default);
    Task<ChannelInfoResponse> AddSourceAsync(SourceConfig request, CancellationToken ct = default);
    Task<ChannelInfoResponse?> UpdateSourceAsync(string path, SourceConfig request, CancellationToken ct = default);
    Task<bool> EnableChannelAsync(string path, CancellationToken ct = default);
    Task<bool> DisableChannelAsync(string path, CancellationToken ct = default);
    Task<bool> RemoveSourceAsync(string path, CancellationToken ct = default);

    Task<ServerMetricsResponse> GetServerMetricsAsync(CancellationToken ct = default);
    Task<ChannelMetricsResponse?> GetChannelMetricsAsync(string path, CancellationToken ct = default);
    Task<SystemMetricsResponse> GetSystemMetricsAsync(CancellationToken ct = default);

    /// <summary>
    /// Загрузка файла в медиахранилище: multipart/form-data POST /api/v1/storage/files (поле "file").
    /// Файл читается в память целиком; возвращается запись хранилища с информацией о контейнере.
    /// </summary>
    Task<UploadFileResponse> UploadStorageFileAsync(string filename, byte[] content, CancellationToken ct = default);

    /// <summary>
    /// Потоковая загрузка файла в медиахранилище с отчётом о прогрессе (доля 0..1). Поток читается
    /// по частям, поэтому файл не нужно держать в памяти целиком. <paramref name="length"/> используется
    /// для Content-Length и расчёта прогресса; при отрицательном значении размер неизвестен.
    /// </summary>
    Task<UploadFileResponse> UploadStorageFileAsync(
        string filename,
        Stream content,
        long length,
        IProgress<double>? progress = null,
        CancellationToken ct = default);

    Task<IReadOnlyList<UploadFileResponse>> GetStorageFilesAsync(CancellationToken ct = default);
    Task<UploadFileResponse?> GetStorageFileAsync(Guid id, CancellationToken ct = default);
    Task<bool> DeleteStorageFileAsync(Guid id, CancellationToken ct = default);
}
