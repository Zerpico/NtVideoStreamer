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

    /// <summary>
    /// Постраничный перечень файлов: <c>GET /api/v2/storage/files?limit=&amp;offset=</c>.
    /// Порядок — <c>upload_date DESC</c>, затем <c>id ASC</c>; он же задан в v1-списке, так что
    /// страницы стыкуются с полным перечнем без пересборки у клиента.
    /// </summary>
    /// <returns>
    /// Страницу либо null, если сервер ответил 404: он не знает v2. null — не ошибка списка, а сигнал
    /// деградировать до <see cref="GetStorageFilesAsync"/>.
    /// </returns>
    /// <remarks>
    /// Сервер зажимает <paramref name="limit"/> в <c>1..200</c> (по умолчанию 50) и
    /// <paramref name="offset"/> до <c>&gt;= 0</c>; принятые значения возвращаются в странице.
    /// </remarks>
    Task<StorageFilePageResponse?> GetStorageFilesPageAsync(int limit = 50, int offset = 0, CancellationToken ct = default);

    Task<UploadFileResponse?> GetStorageFileAsync(Guid id, CancellationToken ct = default);

    /// <summary>
    /// JPEG-превью файла: <c>GET /api/v1/storage/files/{id}/thumbnail</c>. Эндпоинт остался v1 —
    /// в списке превью нет ни в одной версии, поэтому и запрос к нему один и тот же.
    /// </summary>
    /// <returns>Байты JPEG либо null, если превью нет (404) — штатный ответ, а не ошибка.</returns>
    Task<byte[]?> GetStorageThumbnailAsync(Guid id, CancellationToken ct = default);
    Task<bool> DeleteStorageFileAsync(Guid id, CancellationToken ct = default);
}
