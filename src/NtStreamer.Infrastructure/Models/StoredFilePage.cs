namespace NtStreamer.Infrastructure.Models;

/// <summary>
/// Окно перечня файлов хранилища: сами записи и общее их число.
/// </summary>
/// <remarks>
/// <para>
/// Порядок задаёт репозиторий (<c>upload_date DESC</c>, затем <c>id ASC</c>) и на него же смотрит
/// индекс - клиент повторяет его, потому что между страницами сверяются только идентификаторы: если бы
/// порядок плыл, одна и та же запись попадала бы в две страницы подряд, а какая-то не попала бы ни в одну.
/// </para>
/// <para>
/// <see cref="TotalCount"/> - про всё хранилище, а не про окно, поэтому признак «есть ещё что тянуть»
/// считается как <c>offset + items &lt; totalCount</c> и кладётся в ответ тоже.
/// </para>
/// </remarks>
public sealed record StoredFilePage(IReadOnlyList<StoredFileInfo> Items, int TotalCount);
