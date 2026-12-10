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
    /// <summary>
    /// Создаёт (<c>POST</c>) или обновляет (<c>PUT</c>) канал через v2, а на 404 повторяет на v1.
    /// </summary>
    /// <remarks>
    /// Старый сервер на незнакомый маршрут отвечает 404 и молча теряет новый способ задать размер,
    /// поэтому право его применять объявлено версией. Повтор безопасен: 404 на v2 значит, что запрос
    /// не обработан, и двойного канала не появится.
    /// </remarks>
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
    /// Порядок - <c>upload_date DESC</c>, затем <c>id ASC</c>; он же задан в v1-списке, так что
    /// страницы стыкуются с полным перечнем без пересборки у клиента.
    /// </summary>
    /// <returns>
    /// Страницу либо null, если сервер ответил 404: он не знает v2. null - не ошибка списка, а сигнал
    /// деградировать до <see cref="GetStorageFilesAsync"/>.
    /// </returns>
    /// <remarks>
    /// <para>
    /// Сервер зажимает <paramref name="limit"/> в <see cref="StoragePageLimits.Min"/>
    /// ..<see cref="StoragePageLimits.Max"/> и <paramref name="offset"/> до <c>&gt;= 0</c>; принятые
    /// значения возвращаются в странице, и следующее смещение считают по ним, а не по отправленным.
    /// </para>
    /// <para>
    /// 404 на неподдерживаемую версию - семантика самой библиотеки версионирования (начиная с 6.0
    /// несопоставленная версия выдавливается из графа маршрутов, и остаётся 404, а не 400), плюс
    /// запасной маршрут <c>api/{**path}</c> отвечает 404 на любой неизвестный путь API. Оба случая
    /// дают один и тот же ответ, и клиенту этого достаточно: старый сервер на v2 отвечает так, как
    /// не ответил бы ни на что иное.
    /// </para>
    /// </remarks>
    Task<StorageFilePageResponse?> GetStorageFilesPageAsync(
        int limit = StoragePageLimits.Default, int offset = 0, CancellationToken ct = default);

    /// <summary>Страница файлов, отфильтрованных на сервере по имени (частичное совпадение без учёта регистра).</summary>
    Task<StorageFilePageResponse?> SearchStorageFilesPageAsync(
        string search, int limit = StoragePageLimits.Default, int offset = 0, CancellationToken ct = default);

    Task<UploadFileResponse?> GetStorageFileAsync(Guid id, CancellationToken ct = default);

    /// <summary>
    /// JPEG-превью файла: <c>GET /api/v1/storage/files/{id}/thumbnail</c>. Эндпоинт остался v1 -
    /// в списке превью нет ни в одной версии, поэтому и запрос к нему один и тот же.
    /// </summary>
    /// <returns>Байты JPEG либо null, если превью нет (404) - штатный ответ, а не ошибка.</returns>
    Task<byte[]?> GetStorageThumbnailAsync(Guid id, CancellationToken ct = default);
    /// <summary>Проверяет доступность файла Range-запросом без загрузки файла целиком.</summary>
    Task<bool> CheckStorageFileDownloadAsync(Guid id, CancellationToken ct = default);
    Task<bool> DeleteStorageFileAsync(Guid id, CancellationToken ct = default);

    /// <summary>Камеры, карты захвата и микрофоны сервера: <c>GET /api/v1/devices</c>.</summary>
    Task<IReadOnlyList<CaptureDeviceResponse>> GetDevicesAsync(CancellationToken ct = default);

    /// <summary>Устройство с режимами: <c>GET /api/v1/devices/{id}</c>; null - устройства нет.</summary>
    Task<CaptureDeviceDetailsResponse?> GetDeviceAsync(string id, CancellationToken ct = default);

    /// <summary>
    /// Кадр с камеры в JPEG: <c>GET /api/v1/devices/{id}/snapshot</c>; null - устройства нет.
    /// Занятая камера (409), частые запросы (429) и таймаут (504) - исключение с ответом сервера.
    /// </summary>
    Task<byte[]?> GetDeviceSnapshotAsync(string id, CancellationToken ct = default);
}
