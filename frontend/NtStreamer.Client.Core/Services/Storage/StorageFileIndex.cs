using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Core.Models.Storage;
using NtStreamer.SDK;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Core.Services.Storage;

/// <summary>
/// Список файлов медиахранилища: одна запись на файл, обновление на месте, порядок - по дате загрузки
/// (новые сверху). Нужен и странице хранилища, и шагу выбора файла в мастере канала; всё остальное
/// (разворот карточки, удаление, выбор, подсветка перетаскивания) остаётся на странице, потому что
/// страницы эти про один и тот же набор файлов рассказывают разное.
/// <para>
/// Хранилище не сортирует ответ (<c>GetFilesAsync</c> - <c>ToListAsync()</c> без <c>ORDER BY</c>),
/// поэтому порядок - ответственность клиента. Вторичный ключ по имени нужен, чтобы записи, загруженные
/// одной партией, не менялись местами при каждом обновлении.
/// </para>
/// <para>
/// Состояние меняется только на потоке UI (<see cref="IUiDispatcher.InvokeAsync"/>), включая
/// <see cref="StorageFileItem.Update"/>: привязки к записям списка живут там же. Методы асинхронны и
/// завершаются уже после правки коллекции, так что читать <see cref="Files"/> сразу после
/// <c>await</c> безопасно.
/// </para>
/// </summary>
public sealed partial class StorageFileIndex : ObservableObject
{
    private readonly IUiDispatcher _ui;
    private readonly Dictionary<Guid, StorageFileItem> _byId = new();
    private readonly List<StorageFileItem> _ordered = new();

    public StorageFileIndex(IUiDispatcher ui)
    {
        ArgumentNullException.ThrowIfNull(ui);
        _ui = ui;
    }

    /// <summary>Файлы в порядке отображения: новые сверху. Коллекция для привязки, менять её напрямую не нужно.</summary>
    public ObservableCollection<StorageFileItem> Files { get; } = new();

    /// <summary>Перечень хотя бы один раз получен (отличает «загрузок ещё не было» от «хранилище пусто»).</summary>
    [ObservableProperty]
    public partial bool IsLoaded { get; private set; }

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    /// <summary>
    /// Хранилище пусто: список получен, и в нём ни одной записи. Отдельное свойство, а не
    /// <c>Files.Count</c> в привязке, потому что о пустоте шагам и странице сообщает видимость
    /// подписи, а уведомлять о числе нужно всякий раз, когда коллекция меняется на глазах у
    /// виртуализированного списка.
    /// </summary>
    [ObservableProperty]
    public partial bool IsEmpty { get; private set; }

    /// <summary>Записей в списке.</summary>
    public int Count => _ordered.Count;

    /// <summary>
    /// Тянет полный список и приводит локальное состояние к нему: известные записи обновляются на месте
    /// (привязки не теряют фокус), исчезнувшие убираются, новые встают на своё отсортированное место.
    /// </summary>
    /// <remarks>Отмена (<paramref name="cancellationToken"/>) и ошибки сети propagate - решать, показывать ли тост, должен вызывающий.</remarks>
    public async Task RefreshAsync(INtStreamerClient client, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(client);

        await _ui.InvokeAsync(() => IsLoading = true);
        try
        {
            IReadOnlyList<UploadFileResponse> files = await client.GetStorageFilesAsync(cancellationToken);
            await _ui.InvokeAsync(() => Apply(files));
        }
        finally
        {
            await _ui.InvokeAsync(() => IsLoading = false);
        }
    }

    /// <summary>
    /// Вливает результат загрузки в список и возвращает его строку: существующая запись обновляется или
    /// создаётся новая. Только что загруженный файл оказывается на своём месте по дате загрузки.
    /// </summary>
    public async Task<StorageFileItem> MergeAsync(UploadFileResponse uploaded, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(uploaded);

        StorageFileItem? merged = null;
        await _ui.InvokeAsync(() =>
        {
            if (_byId.TryGetValue(uploaded.Id, out StorageFileItem? existing))
            {
                existing.Update(uploaded);
                merged = existing;
            }
            else
            {
                merged = new StorageFileItem(uploaded);
                InsertSorted(merged);
            }

            IsLoaded = true;
            Project();
        });

        return merged ?? throw new InvalidOperationException("Файл не добавился в список хранилища.");
    }

    /// <summary>Убирает запись из списка (вызов с сервером - забота вызывающего). True, если такая запись была.</summary>
    public async Task<bool> RemoveAsync(Guid id)
    {
        bool removed = false;

        await _ui.InvokeAsync(() =>
        {
            if (!_byId.TryGetValue(id, out StorageFileItem? item))
            {
                return;
            }

            Drop(item);
            removed = true;
            Project();
        });

        return removed;
    }

    /// <summary>Запись по идентификатору; null - файла в списке нет (ещё не загружен или удалён).</summary>
    public StorageFileItem? FindById(Guid id)
    {
        return _byId.GetValueOrDefault(id);
    }

    /// <summary>
    /// Похожая запись на уже загруженный файл: то же имя и тот же размер. Перед повторной загрузкой
    /// стоит спросить пользователя, нужен ли второй экземпляр - хранилище не дедуплицирует и создаст
    /// новую запись с новым идентификатором.
    /// </summary>
    /// <remarks>
    /// Эвристика: сервер санитизирует имя при сохранении, поэтому локальное имя файла может не совпадать
    /// с хранильным, а размер совпадает всегда.
    /// </remarks>
    public StorageFileItem? FindDuplicate(string fileName, long length)
    {
        foreach (StorageFileItem item in _ordered)
        {
            if (item.Length == length && string.Equals(item.Name, fileName, StringComparison.OrdinalIgnoreCase))
            {
                return item;
            }
        }

        return null;
    }

    /// <summary>Приводит локальное состояние к полученному перечню.</summary>
    private void Apply(IReadOnlyList<UploadFileResponse> files)
    {
        var seen = new HashSet<Guid>();

        foreach (UploadFileResponse file in files)
        {
            if (!seen.Add(file.Id))
            {
                continue;
            }

            if (_byId.TryGetValue(file.Id, out StorageFileItem? existing))
            {
                existing.Update(file);
            }
            else
            {
                InsertSorted(new StorageFileItem(file));
            }
        }

        foreach (StorageFileItem item in _ordered.ToArray())
        {
            if (!seen.Contains(item.Id))
            {
                Drop(item);
            }
        }

        IsLoaded = true;
        Project();
    }

    /// <summary>Вставляет запись на место, которое ей даёт сортировка.</summary>
    private void InsertSorted(StorageFileItem item)
    {
        int index = 0;
        while (index < _ordered.Count && Compare(_ordered[index], item) < 0)
        {
            index++;
        }

        _ordered.Insert(index, item);
        _byId[item.Id] = item;
    }

    private void Drop(StorageFileItem item)
    {
        _ordered.Remove(item);
        _byId.Remove(item.Id);
    }

    /// <summary>Свежие записи сверху; одинаковая дата - порядок по имени.</summary>
    private static int Compare(StorageFileItem left, StorageFileItem right)
    {
        int byDate = right.UploadDate.CompareTo(left.UploadDate);
        return byDate != 0 ? byDate : string.CompareOrdinal(left.Name, right.Name);
    }

    /// <summary>
    /// Разностно переносит содержимое <see cref="_ordered"/> в коллекцию привязки: ничего не удалённое
    /// не исчезает и не пересоздаётся, поэтому списки не дёргаются при каждом обновлении.
    /// </summary>
    private void Project()
    {
        for (int i = Files.Count - 1; i >= 0; i--)
        {
            if (!_byId.ContainsKey(Files[i].Id))
            {
                Files.RemoveAt(i);
            }
        }

        for (int target = 0; target < _ordered.Count; target++)
        {
            StorageFileItem wanted = _ordered[target];
            int current = Files.IndexOf(wanted);

            if (current < 0)
            {
                Files.Insert(Math.Min(target, Files.Count), wanted);
            }
            else if (current != target)
            {
                Files.Move(current, target);
            }
        }

        IsEmpty = _ordered.Count == 0;
    }
}
