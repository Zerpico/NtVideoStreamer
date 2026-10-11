using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Core.Models.Storage;
using NtStreamer.SDK;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Core.Services.Storage;

/// <summary>
/// Список файлов медиахранилища, собранный по страницам: одна запись на файл, обновление на месте,
/// порядок - по дате загрузки (новые сверху). Нужен и странице хранилища, и шагу выбора файла в мастере
/// канала; всё остальное (разворот карточки, удаление, выбор, подсветка перетаскивания) остаётся на
/// странице, потому что страницы эти про один и тот же набор файлов рассказывают разное.
/// <para>
/// Тянет окно (<c>GET /api/v2/storage/files?limit=&amp;offset=</c>) и держит ровно то, что успели
/// попросить: <see cref="RefreshAsync"/> начинается с первой страницы, <see cref="LoadNextPageAsync"/>
/// добирает следующие. Сервер без v2 отвечает 404 - тогда перечень берётся целиком через v1 и
/// <see cref="HasMore"/> остаётся ложным: старый сервер не ломает шаг, он лишь лишает его постраничности.
/// </para>
/// <para>
/// Порядок страниц задаёт сервер (<c>upload_date DESC</c>, затем <c>id ASC</c>), и он - единственный
/// источник истины для уже загруженных строк. Локальный компаратор нужен только записям, которых в
/// страницах ещё нет: свежей загрузке и карточке, поднятой по идентификатору при правке канала.
/// Окна склеиваются по идентификаторам, поэтому повтор между страницами отбрасывается, а не удваивается.
/// </para>
/// <para>
/// Состояние меняется только на потоке UI (<see cref="IUiDispatcher.InvokeAsync"/>), включая
/// <see cref="StorageFileItem.Update"/>: привязки к записям списка живут там же. Методы асинхронны и
/// завершаются уже после правки коллекции, так что читать <see cref="Files"/> сразу после <c>await</c>
/// безопасно.
/// </para>
/// <para>
/// Синхронные члены - <see cref="Pin"/>, <see cref="Unpin"/>, <see cref="FindById"/>,
/// <see cref="FindDuplicate"/> - в диспетчер не ходят (им нечего возвращать из очереди) и потому
/// читают и пишут словари напрямую. Они обращаются к тому же состоянию, что и асинхронные методы,
/// поэтому требуют поток UI так же, как если бы ждали диспетчер: вызвать один из них из continuation
/// после <c>ConfigureAwait(false)</c> - значит завести гонку в тех же словарях, по которым
/// идут окна.
/// </para>
/// </summary>
public sealed partial class StorageFileIndex : ObservableObject
{
    /// <summary>
    /// Размер окна по умолчанию: шаг мастера показывает несколько строк, и тянуть
    /// <see cref="StoragePageLimits.Default"/> ради одного видимого окна незачем.
    /// </summary>
    /// <remarks>
    /// Это выбор клиента, а не контракт сервера: собственное окно клиента обязано уложиться в
    /// <see cref="StoragePageLimits.Min"/>..<see cref="StoragePageLimits.Max"/>, и сервер вернёт
    /// принятое значение, если тот попросит больше.
    /// </remarks>
    public const int DefaultPageSize = 10;

    private readonly IUiDispatcher _ui;
    private readonly Dictionary<Guid, StorageFileItem> _byId = new();
    private readonly List<StorageFileItem> _ordered = new();

    /// <summary>Идентификаторы из окон: по ним склеиваются страницы и чистится список при обновлении.</summary>
    private readonly HashSet<Guid> _pagedIds = new();

    /// <summary>Закреплённые записи - переживают <see cref="RefreshAsync"/>, даже если не попали в окно.</summary>
    private readonly HashSet<Guid> _pinnedIds = new();

    /// <summary>Сериализует обновление и догрузку: обе двигают одно и то же окно.</summary>
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>Принятый сервером размер окна; отличается от запрошенного, если тот зажал его.</summary>
    private int _limit;

    /// <summary>Следующее смещение: сколько строк перечня уже отдано окнами.</summary>
    private int _nextOffset;

    /// <summary>Сервер не знает v2: список приходит одним целиком и догрузок нет.</summary>
    private bool _fallback;

    /// <param name="ui">Диспетчер потока UI: коллекция и свойства меняются только через него.</param>
    /// <param name="pageSize">
    /// Размер окна в границах сервера; принятое значение всегда берётся из ответа сервера.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Окно вне <see cref="StoragePageLimits.Min"/>..<see cref="StoragePageLimits.Max"/>: сервер зажал
    /// бы его молча, и список жил бы с размером, которого вызывающий не просил.
    /// </exception>
    public StorageFileIndex(IUiDispatcher ui, int pageSize = DefaultPageSize)
    {
        ArgumentNullException.ThrowIfNull(ui);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, StoragePageLimits.Min);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(pageSize, StoragePageLimits.Max);

        _ui = ui;
        _limit = pageSize;
    }

    /// <summary>Файлы в порядке отображения: новые сверху. Коллекция для привязки, менять её напрямую не нужно.</summary>
    public ObservableCollection<StorageFileItem> Files { get; } = new();

    /// <summary>Перечень хотя бы один раз получен (отличает «загрузок ещё не было» от «хранилище пусто»).</summary>
    [ObservableProperty]
    public partial bool IsLoaded { get; private set; }

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    /// <summary>
    /// Догружается следующее окно. Отдельно от <see cref="IsLoading"/>, чтобы индикатор первого экрана
    /// не мигал заново на каждой догрузке и кнопка «ещё» могла остаться на месте.
    /// </summary>
    [ObservableProperty]
    public partial bool IsLoadingMore { get; private set; }

    /// <summary>
    /// В списке ни одной записи. Отдельное свойство, а не <c>Files.Count</c> в привязке, потому что
    /// о пустоте шагам и странице сообщает видимость подписи, а уведомлять о числе нужно всякий раз,
    /// когда коллекция меняется на глазах у виртуализированного списка.
    /// </summary>
    [ObservableProperty]
    public partial bool IsEmpty { get; private set; }

    /// <summary>За занятым окном в хранилище ещё есть записи.</summary>
    [ObservableProperty]
    public partial bool HasMore { get; private set; }

    /// <summary>Записей во всём хранилище по последнему ответу сервера (не в окне).</summary>
    [ObservableProperty]
    public partial int TotalCount { get; private set; }

    /// <summary>Записей, которые сейчас держатся в списке.</summary>
    [ObservableProperty]
    public partial int LoadedCount { get; private set; }

    /// <summary>
    /// Начинает перечень заново с первой страницы: известные записи обновляются на месте (привязки не
    /// теряют фокус), исчезнувшие убираются, кроме закреплённых, новые встают на своё место.
    /// </summary>
    /// <remarks>Отмена (<paramref name="cancellationToken"/>) и ошибки сети propagate - решать, показывать ли тост, должен вызывающий.</remarks>
    public async Task RefreshAsync(INtStreamerClient client, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(client);

        // Обновление ждёт окончания догрузки: окно в этот момент как раз двигается, и два параллельных
        // читателя оставили бы список посреди страницы.
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await _ui.InvokeAsync(() => IsLoading = true);
            try
            {
                StorageFilePageResponse? page = await client.GetStorageFilesPageAsync(_limit, 0, cancellationToken);
                if (page is null)
                {
                    IReadOnlyList<UploadFileResponse> files = await client.GetStorageFilesAsync(cancellationToken);
                    await _ui.InvokeAsync(() => ApplyFullList(files));
                    return;
                }

                await _ui.InvokeAsync(() => ApplyPage(page));
            }
            finally
            {
                await _ui.InvokeAsync(() => IsLoading = false);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Добирает следующее окно и дописывает его в конец списка.</summary>
    /// <returns>
    /// True - окно сдвинулось и список пополнился; false - тянуть нечего, идёт другое чтение списка,
    /// список опросил старый сервер или страница не принесла ничего нового.
    /// </returns>
    /// <remarks>
    /// Ошибки propagate. Список при этом остаётся на тех окнах, что успели прийти: догрузка не откатывает
    /// уже показанное и не сбрасывает выбор.
    /// </remarks>
    public async Task<bool> LoadNextPageAsync(INtStreamerClient client, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(client);

        if (!HasMore)
        {
            return false;
        }

        // Догрузка не ждёт освобождения гейта: прокрутка зовёт её часто, а очередь из одинаковых окон
        // нужна только одна.
        if (!await _gate.WaitAsync(TimeSpan.Zero, cancellationToken))
        {
            return false;
        }

        try
        {
            if (!HasMore || IsLoading)
            {
                return false;
            }

            await _ui.InvokeAsync(() => IsLoadingMore = true);
            try
            {
                StorageFilePageResponse? page =
                    await client.GetStorageFilesPageAsync(_limit, _nextOffset, cancellationToken);
                if (page is null)
                {
                    // Старый сервер не должен получать запрос на каждую прокрутку: окно закрывается.
                    await _ui.InvokeAsync(() =>
                    {
                        _fallback = true;
                        HasMore = false;
                    });
                    return false;
                }

                // Догрузка считается состоявшейся, только если окно реально сдвинулось.
                bool progressed = false;
                await _ui.InvokeAsync(() => progressed = AppendPage(page));
                return progressed;
            }
            finally
            {
                await _ui.InvokeAsync(() => IsLoadingMore = false);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Закрепляет запись: она переживает обновление списка, даже если не попала в окно. Так выбранный
    /// файл мастера не исчезает, пока пользователь долистывает хранилище.
    /// </summary>
    /// <remarks>Вызывать из потока UI - см. замечание о синхронных членах в описании класса.</remarks>
    public void Pin(StorageFileItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        _pinnedIds.Add(item.Id);
    }

    /// <summary>
    /// Открепляет запись. Освобождённая карточка, которой нет в окнах, остаётся в списке до ближайшего
    /// обновления: вырвать строку сразу означало бы выдернуть её из-под курсора в момент, когда
    /// пользователь только что выбрал другую.
    /// </summary>
    /// <remarks>Вызывать из потока UI - см. замечание о синхронных членах в описании класса.</remarks>
    public void Unpin(StorageFileItem? item)
    {
        if (item is not null)
        {
            _pinnedIds.Remove(item.Id);
        }
    }

    /// <summary>
    /// Вливает результат загрузки в список и возвращает его строку: существующая запись обновляется или
    /// создаётся новая. Только что загруженный файл встаёт на своё место по дате загрузки.
    /// </summary>
    /// <remarks>
    /// Счётчик всего хранилища растёт вместе с записью: файл появился на сервере уже после того,
    /// как окно его видело.
    /// </remarks>
    public Task<StorageFileItem> MergeAsync(UploadFileResponse uploaded, CancellationToken cancellationToken = default)
    {
        return UpsertLocalAsync(uploaded, countOnServer: true, pin: false, cancellationToken);
    }

    /// <summary>
    /// Принимает уже лежащий на сервере файл, поднятый по идентификатору, - например выбранный в
    /// редактируемом канале, который не попал в первую страницу, - и закрепляет его.
    /// </summary>
    /// <remarks>В отличие от <see cref="MergeAsync"/>, счётчик не трогает: файл в нём уже учтён.</remarks>
    public Task<StorageFileItem> AdoptAsync(UploadFileResponse file, CancellationToken cancellationToken = default)
    {
        return UpsertLocalAsync(file, countOnServer: false, pin: true, cancellationToken);
    }

    /// <summary>
    /// Убирает запись из списка (вызов с сервером - забота вызывающего). True, если такая запись была.
    /// </summary>
    /// <remarks>
    /// Окно отступает на одну позицию, если запись уже была потреблена: иначе удаление в середине
    /// уже показанного перепрыгнуло бы следующую запись на догрузке.
    /// </remarks>
    public async Task<bool> RemoveAsync(Guid id)
    {
        bool removed = false;

        await _ui.InvokeAsync(() =>
        {
            if (!_byId.TryGetValue(id, out StorageFileItem? item))
            {
                return;
            }

            // Проверяется до Drop: тот убирает идентификатор из окон, а ответ на вопрос «это окно
            // уже потреблённое» нужен именно о том состоянии, в котором запись удаляется.
            bool wasPaged = _pagedIds.Contains(item.Id);

            Drop(item);

            // Серверный список укорачивается перед нашим смещением: удаление записи внутри
            // потреблённых окон подтягивает всё, что было после неё, на одну позицию вверх. Без
            // сдвига следующее окно запросят по старому смещению - и запись, вставшая на место
            // удалённой, не покажется никогда, пока список не обновят целиком.
            if (wasPaged)
            {
                _nextOffset = Math.Max(0, _nextOffset - 1);
            }

            // Файла на сервере больше нет - счётчик всего хранилища уходит вместе с ним.
            TotalCount = Math.Max(0, TotalCount - 1);
            HasMore = !_fallback && _nextOffset < TotalCount;

            removed = true;
            Project();
        });

        return removed;
    }

    /// <summary>Запись по идентификатору; null - файла в списке нет (ещё не догружен или удалён).</summary>
    /// <remarks>Вызывать из потока UI - см. замечание о синхронных членах в описании класса.</remarks>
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
    /// с хранильным, а размер совпадает всегда. Ищет по уже догруженным окнам, поэтому файл за их
    /// пределами не находит - это предложение загрузить копию, а не проверка целостности хранилища.
    /// <para>Вызывать из потока UI - см. замечание о синхронных членах в описании класса.</para>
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

    /// <summary>Обновляет или создаёт строку мимо окон: результат загрузки либо карточка, поднятая по id.</summary>
    private async Task<StorageFileItem> UpsertLocalAsync(UploadFileResponse file, bool countOnServer, bool pin,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);

        // Отмена мастера означает, что список уже не нужен: править его после этого - значит оставить
        // запись, которая переживёт свой же шаг.
        cancellationToken.ThrowIfCancellationRequested();

        StorageFileItem? merged = null;
        await _ui.InvokeAsync(() =>
        {
            StorageFileItem item = Upsert(file, out bool created);
            if (created)
            {
                PlaceStray(item);
                if (countOnServer)
                {
                    // Файла не было в окнах, но на сервере он теперь есть.
                    TotalCount++;
                    HasMore = !_fallback && _nextOffset < TotalCount;
                }
            }

            if (pin)
            {
                Pin(item);
            }

            IsLoaded = true;
            Project();
            merged = item;
        });

        return merged ?? throw new InvalidOperationException("Файл не добавился в список хранилища.");
    }

    /// <summary>Приводит список к первой странице: окно начинается заново, всё лишнее убирается.</summary>
    private void ApplyPage(StorageFilePageResponse page)
    {
        _pagedIds.Clear();
        List<StorageFileItem> rows = TakePage(page.Items);
        ReplaceRows(rows, page.Offset + page.Items.Count, page.TotalCount, fallback: false, limit: page.Limit,
            serverHasMore: page.HasMore);
    }

    /// <summary>
    /// Дописывает следующее окно в конец списка: лежащие строки не трогаются, прокрутка остаётся.
    /// </summary>
    /// <returns>True - окно сдвинулось; false - страница не принесла ничего нового.</returns>
    private bool AppendPage(StorageFilePageResponse page)
    {
        var fresh = new List<StorageFileItem>(page.Items.Count);
        TakePage(page.Items, fresh);

        // Следующее окно старше всего, что уже лежит, поэтому дописывается в хвост без перестановок.
        foreach (StorageFileItem row in fresh)
        {
            _ordered.Add(row);
        }

        AdoptLimit(page.Limit);
        int advanced = page.Offset + page.Items.Count;

        // Окно сдвигается только вперёд: сервер, верни он прежнее смещение, заставил бы запрашивать
        // одно и то же окно без конца.
        bool stalled = advanced <= _nextOffset && fresh.Count == 0;
        _nextOffset = Math.Max(_nextOffset, advanced);
        TotalCount = page.TotalCount;
        IsLoaded = true;

        // Страница не принесла ни одной записи и не сдвинула смещение: сервер обещает ещё, но отдать
        // не может. Окно закрывается - иначе «показать ещё» превращается в вечный запрос пустоты.
        HasMore = !_fallback && !stalled && page.HasMore && _nextOffset < TotalCount;
        Project();
        return !stalled;
    }

    /// <summary>Сервер без v2: весь перечень одним списком, окно закрывается сразу.</summary>
    private void ApplyFullList(IReadOnlyList<UploadFileResponse> files)
    {
        _pagedIds.Clear();
        List<StorageFileItem> rows = TakePage(files);
        ReplaceRows(rows, rows.Count, rows.Count, fallback: true, limit: 0, serverHasMore: false);
    }

    /// <summary>
    /// Берёт окно в список: повтор в пределах окна отбрасывается, известная запись обновляется на месте.
    /// </summary>
    /// <param name="items">Записи страницы.</param>
    /// <param name="fresh">Сюда - только вновь созданные строки: им место в хвосте, остальным там, где они уже стоят.</param>
    private List<StorageFileItem> TakePage(IReadOnlyList<UploadFileResponse> items,
        List<StorageFileItem>? fresh = null)
    {
        var rows = new List<StorageFileItem>(items.Count);
        foreach (UploadFileResponse dto in items)
        {
            // Окна склеиваются по идентификаторам: повтор между страницами отбрасывается здесь же,
            // а известная запись обновляется на месте, чтобы привязки строки не сбросились.
            if (!_pagedIds.Add(dto.Id))
            {
                continue;
            }

            StorageFileItem row = Upsert(dto, out bool created);
            rows.Add(row);
            if (created)
            {
                fresh?.Add(row);
            }
        }

        return rows;
    }

    /// <summary>
    /// Заменяет оконную часть списка свежими строками: исчезнувшие незакреплённые записи уходят,
    /// локальные (загрузка, карточка по id) встают на свои места по дате.
    /// </summary>
    /// <remarks>
    /// <paramref name="serverHasMore"/> - признак «за окном ещё есть» из ответа сервера: арифметика
    /// смещения считает то же самое, но слово сервера старше, потому что только он знает, сколько
    /// записей этим запросом вообще достижимо.
    /// </remarks>
    private void ReplaceRows(List<StorageFileItem> rows, int windowSize, int totalCount, bool fallback, int limit,
        bool serverHasMore)
    {
        PruneUnpaged();
        _ordered.Clear();
        _ordered.AddRange(rows);
        foreach (StorageFileItem stray in LocalRows())
        {
            PlaceStray(stray);
        }

        AdoptLimit(limit);
        _nextOffset = windowSize;
        _fallback = fallback;
        TotalCount = totalCount;
        IsLoaded = true;
        HasMore = !_fallback && serverHasMore && _nextOffset < TotalCount;
        Project();
    }

    /// <summary>Принятый сервером размер окна становится рабочим: смещение считается по нему, а не по запрошенному.</summary>
    private void AdoptLimit(int limit)
    {
        if (limit > 0)
        {
            _limit = limit;
        }
    }

    /// <summary>Убирает строки, которых нет в свежем окне: закреплённые переживают обновление.</summary>
    private void PruneUnpaged()
    {
        for (int i = _ordered.Count - 1; i >= 0; i--)
        {
            StorageFileItem item = _ordered[i];
            if (_pagedIds.Contains(item.Id) || _pinnedIds.Contains(item.Id))
            {
                continue;
            }

            _ordered.RemoveAt(i);
            _byId.Remove(item.Id);
        }
    }

    /// <summary>Строки, которых нет в окнах: закреплённые загрузки и карточки, поднятые по идентификатору.</summary>
    private List<StorageFileItem> LocalRows()
    {
        var locals = new List<StorageFileItem>();
        foreach (StorageFileItem item in _byId.Values)
        {
            if (!_pagedIds.Contains(item.Id))
            {
                locals.Add(item);
            }
        }

        return locals;
    }

    private StorageFileItem Upsert(UploadFileResponse dto, out bool created)
    {
        if (_byId.TryGetValue(dto.Id, out StorageFileItem? existing))
        {
            existing.Update(dto);
            created = false;
            return existing;
        }

        var item = new StorageFileItem(dto);
        _byId[dto.Id] = item;
        created = true;
        return item;
    }

    private void Drop(StorageFileItem item)
    {
        _ordered.Remove(item);
        _byId.Remove(item.Id);
        _pagedIds.Remove(item.Id);
        _pinnedIds.Remove(item.Id);
    }

    /// <summary>Вставляет локальную запись на место, которое ей даёт сортировка окон (новые сверху).</summary>
    private void PlaceStray(StorageFileItem item)
    {
        int index = 0;
        while (index < _ordered.Count && Compare(_ordered[index], item) < 0)
        {
            index++;
        }

        _ordered.Insert(index, item);
    }

    /// <summary>
    /// Порядок, совпадающий с серверным: свежие сверху, при равных датах - по идентификатору. Нужен
    /// только локальным записям: строки окон приходят уже отсортированными, и переставлять их по своему
    /// компаратору значило бы расходиться со смещением сервера.
    /// </summary>
    private static int Compare(StorageFileItem left, StorageFileItem right)
    {
        int byDate = right.UploadDate.CompareTo(left.UploadDate);
        return byDate != 0 ? byDate : left.Id.CompareTo(right.Id);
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

        if (!TryAppendTail())
        {
            Realign();
        }

        LoadedCount = _ordered.Count;
        IsEmpty = _ordered.Count == 0;
    }

    /// <summary>
    /// Быстрый путь догрузки: то, что уже лежит, стоит теми же строками и в том же порядке - тогда новые
    /// просто дописываются в хвост, и виртуализация сохраняет прокрутку.
    /// </summary>
    private bool TryAppendTail()
    {
        if (Files.Count > _ordered.Count)
        {
            return false;
        }

        for (int i = 0; i < Files.Count; i++)
        {
            if (!ReferenceEquals(Files[i], _ordered[i]))
            {
                return false;
            }
        }

        for (int i = Files.Count; i < _ordered.Count; i++)
        {
            Files.Add(_ordered[i]);
        }

        return true;
    }

    /// <summary>
    /// Сверяет порядок списков минимальными перестановками. Поиск идёт от целевой позиции, поэтому
    /// уже стоящая на месте строка стоит O(1), а не O(n), как при поиске с начала списка.
    /// </summary>
    private void Realign()
    {
        for (int target = 0; target < _ordered.Count; target++)
        {
            StorageFileItem wanted = _ordered[target];
            int current = IndexOf(Files, wanted, target);
            if (current == target)
            {
                continue;
            }

            if (current < 0)
            {
                Files.Insert(Math.Min(target, Files.Count), wanted);
            }
            else
            {
                Files.Move(current, target);
            }
        }
    }

    private static int IndexOf(ObservableCollection<StorageFileItem> items, StorageFileItem wanted, int from)
    {
        for (int i = from; i < items.Count; i++)
        {
            if (ReferenceEquals(items[i], wanted))
            {
                return i;
            }
        }

        return -1;
    }
}
