namespace NtStreamer.SDK.Models;

/// <summary>Параметры потоковой загрузки файлов в хранилище.</summary>
public static class StorageUploadLimits
{
    /// <summary>
    /// Размер одного chunk в браузерной загрузке. Через HTTP/1.1 браузер не умеет
    /// отправлять тело запроса потоком, поэтому файл режется на куски такого размера.
    /// </summary>
    public const int ChunkSize = 4 * 1024 * 1024;
}
