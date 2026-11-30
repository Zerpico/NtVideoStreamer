namespace NtStreamer.SDK.Models.Responses;

/// <summary>
/// Страница перечня файлов хранилища: <c>GET /api/v2/storage/files?limit=&amp;offset=</c>.
/// </summary>
/// <remarks>
/// <para>
/// Элементы — те же <see cref="UploadFileResponse"/>, что и в v1-списке: строке списка не нужен второй
/// набор моделей, а мастеру канала — второй способ описать выбранный файл.
/// </para>
/// <para>
/// <see cref="Limit"/> и <see cref="Offset"/> возвращаются нормализованными (сервер зажимает их в
/// <c>1..200</c> и <c>&gt;= 0</c>), поэтому клиент продвигает окно по ним, а не по тем значениям,
/// которые отправил.
/// </para>
/// </remarks>
public sealed class StorageFilePageResponse
{
    /// <summary>Записи страницы в порядке <c>upload_date DESC</c>, затем <c>id ASC</c>.</summary>
    public IReadOnlyList<UploadFileResponse> Items { get; set; } = [];

    /// <summary>Записей во всём хранилище на момент запроса (не в странице).</summary>
    public int TotalCount { get; set; }

    /// <summary>Размер окна, который сервер принял к исполнению.</summary>
    public int Limit { get; set; }

    /// <summary>Смещение окна, которое сервер принял к исполнению.</summary>
    public int Offset { get; set; }

    /// <summary>Нормализованный поисковый фильтр, который сервер применил; null для полного списка.</summary>
    public string? Search { get; set; }

    /// <summary>За этим окном в хранилище ещё есть записи (<c>offset + items &lt; totalCount</c>).</summary>
    public bool HasMore { get; set; }
}
