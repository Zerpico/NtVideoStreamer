using System.ComponentModel;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Core.Models.Storage;
using NtStreamer.Client.Core.Services.Storage;
using NtStreamer.Client.Ui.Services;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Ui.ViewModels.Pages.ChannelWizard;

/// <summary>Выбор файла из хранилища и загрузка новых.</summary>
/// <remarks>
/// <para>
/// Очередь живёт до закрытия мастера. Черновик хранит объект списка для сохранения выделения.
/// </para>
/// <para>
/// Список тянется страницами: шаг показывает те окна, что успели долистать, а превью рисуется только
/// для выбранного файла - картинки в строках списка стоили бы дороже, чем они дают.
/// </para>
/// </remarks>
public sealed partial class FileSourceStepViewModel : WizardStepViewModel
{
    /// <summary>Не более трёх загрузок одновременно, как на странице медиахранилища.</summary>
    private const int MaxParallelUploads = 3;

    /// <summary>
    /// Ширина, до которой декодируется превью: сервер делает кадр ровно в 320 px
    /// (<c>DemuxerMediaInfoBuilder.ThumbnailWidth</c>), и панели шага этого хватает с запасом.
    /// Декодировать шире исходника - значит заплатить памятью за пиксели, которых в файле нет.
    /// </summary>
    private const int PreviewDecodeWidth = 320;

    /// <summary>Сколько картинок превью держится в памяти: столько, сколько успели посмотреть подряд.</summary>
    private const int PreviewCacheSize = 4;

    private readonly StorageFileIndex _index;
    private readonly StorageUploadQueue _queue;
    private readonly Dictionary<Guid, IImage> _previews = [];
    private readonly Queue<Guid> _previewOrder = new();
    private CancellationTokenSource? _previewRequest;
    private bool _disposed;
    private int _loadVersion;
    private int _previewVersion;

    public FileSourceStepViewModel(ChannelWizardViewModel wizard)
        : base(wizard)
    {
        // Клиент доступен после PrepareAsync.
        _index = new StorageFileIndex(wizard.Ui);
        _index.PropertyChanged += OnIndexChanged;
        _queue = new StorageUploadQueue(_index, wizard.Client, wizard.Ui, wizard.Toasts, MaxParallelUploads);
        _queue.Uploaded += OnUploaded;
    }

    public override string Title => "Файл";

    /// <summary>Список хранилища: страницы, порядок (новые сверху), <c>IsLoading</c>, <c>IsEmpty</c>, <c>HasMore</c>.</summary>
    public StorageFileIndex Index => _index;

    /// <summary>Очередь загрузок этого шага: прогресс, отмена, повтор на месте.</summary>
    public StorageUploadQueue Queue => _queue;

    /// <summary>Превью выбранного файла: одна картинка на выбор, а не на строку списка.</summary>
    public SelectedFilePreview Preview { get; } = new();

    /// <summary>Подпись «показано N из M» под списком.</summary>
    public string ShowingText => $"Показано {_index.LoadedCount} из {_index.TotalCount}";

    /// <summary>Под списком есть что показать: счётчик или кнопку догрузки.</summary>
    public bool IsPaginationVisible => _index.IsLoaded && _index.TotalCount > 0;

    /// <summary>Ошибка последней догрузки: список и выбор при этом остаются как были.</summary>
    [ObservableProperty]
    public partial string? LoadMoreError { get; private set; }

    /// <summary>Файлы перетаскиваются на шаг; зона подсвечивается, пока они над ней.</summary>
    [ObservableProperty]
    public partial bool IsDropActive { get; private set; }

    /// <summary>Выделенная строка списка; назначение сразу пишет файл в черновик.</summary>
    [ObservableProperty]
    public partial StorageFileItem? Selected { get; set; }

    partial void OnSelectedChanged(StorageFileItem? value)
    {
        if (Draft.File is { } previous && !ReferenceEquals(previous, value))
        {
            _index.Unpin(previous);
        }

        Draft.File = value;

        if (value is not null)
        {
            // Выбор переживает и обновление списка, и догрузку: иначе, выбрав файл за пределами окна,
            // пользователь потерял бы его при первом же обновлении.
            _index.Pin(value);
        }

        // Полоса «выберите файл» уходит, как только выбор появился, - не дожидаясь «Далее».
        Validate();
        ShowPreview(value);
    }

    public override Task OnEnterAsync(CancellationToken cancellationToken) => LoadAsync();

    /// <summary>Выбрать несколько файлов и поставить их в общую очередь загрузки.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task PickAsync()
    {
        IReadOnlyList<PickedFile> picked = await Wizard.Picker.PickMultipleAsync(Wizard.Token);
        await AddAsync(picked);
    }

    /// <summary>Принимать перетаскивание можно, только если в нём файлы.</summary>
    [RelayCommand]
    private void DragOver(DragEventArgs e)
    {
        bool hasFiles = e.DataTransfer.Contains(DataFormat.File);
        e.DragEffects = hasFiles ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
        IsDropActive = hasFiles;
    }

    [RelayCommand]
    private void DragLeave(DragEventArgs e)
    {
        e.Handled = true;
        IsDropActive = false;
    }

    /// <summary>Загрузить всё, что бросили на шаг: партия принимается одной командой, выбор - за последним.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task DropAsync(DragEventArgs e)
    {
        e.Handled = true;
        IsDropActive = false;

        IStorageItem[]? items = e.DataTransfer.TryGetFiles();
        if (items is null)
        {
            return;
        }

        await AddAsync(items.OfType<IStorageFile>().Select(AvaloniaFilePicker.ToPickedFile));
    }

    [RelayCommand]
    private void CancelUpload(StorageUploadItem item) => _queue.Cancel(item);

    [RelayCommand]
    private void RetryUpload(StorageUploadItem item) => _queue.Retry(item);

    [RelayCommand]
    private void RemoveUpload(StorageUploadItem item) => _queue.Remove(item);

    [RelayCommand]
    private void ClearFinishedUploads() => _queue.ClearFinished();

    /// <summary>
    /// Сбрасывает выбор: карточка выбора уходит, список отвязывается от файла, а шаг снова требует
    /// источник. Нужен, потому что клик по уже выделенной строке выбора не снимает.
    /// </summary>
    [RelayCommand]
    private void ClearSelection() => Selected = null;

    /// <summary>Догружает следующее окно списка. Зовётся и кнопкой, и прокруткой до конца.</summary>
    [RelayCommand(AllowConcurrentExecutions = false, CanExecute = nameof(CanLoadMore))]
    private async Task LoadMoreAsync()
    {
        if (_disposed)
        {
            return;
        }

        string? failure = null;
        try
        {
            await _index.LoadNextPageAsync(Wizard.Client, Wizard.Token);
        }
        catch (OperationCanceledException) when (Wizard.Token.IsCancellationRequested)
        {
            return;
        }
        catch (Exception e)
        {
            failure = e.Message;
        }

        if (_disposed || Wizard.Token.IsCancellationRequested)
        {
            return;
        }

        // Догрузка ничего не откатывает: показанные окна, прокрутка и выбор остаются. Поэтому здесь
        // только подпись и тост, а StepError не трогаем - выбор в черновике цел.
        LoadMoreError = failure is null ? null : $"Не удалось догрузить файлы: {failure}";
        if (failure is not null)
        {
            Wizard.Toasts.Error("Файлы не догружены", failure);
        }
    }

    /// <summary>
    /// Догрузка доступна, только когда за окном ещё есть записи и никакой другой поход за списком
    /// не идёт. Сюда же упирается защита от шторма: поведение прокрутки зовёт команду на каждое
    /// изменение конца списка, а <see cref="StorageFileIndex"/> отбивает параллельные запросы сам.
    /// </summary>
    private bool CanLoadMore() =>
        !_disposed && _index.HasMore && !_index.IsLoading && !_index.IsLoadingMore;

    /// <summary>Список меняется на потоке UI - там же пересчитываются доступность догрузки и подписи.</summary>
    private void OnIndexChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(StorageFileIndex.HasMore)
                or nameof(StorageFileIndex.IsLoading)
                or nameof(StorageFileIndex.IsLoadingMore):
                LoadMoreCommand.NotifyCanExecuteChanged();
                OnPropertyChanged(nameof(IsPaginationVisible));
                OnPropertyChanged(nameof(ShowingText));
                return;

            case nameof(StorageFileIndex.IsLoaded)
                or nameof(StorageFileIndex.LoadedCount)
                or nameof(StorageFileIndex.TotalCount):
                OnPropertyChanged(nameof(IsPaginationVisible));
                OnPropertyChanged(nameof(ShowingText));
                return;
        }
    }

    /// <summary>Обновляет список вне загрузок, чтобы не потерять новые файлы.</summary>
    private async Task LoadAsync()
    {
        if (_disposed) return;
        int version = ++_loadVersion;
        if (_queue.IsBusy)
        {
            // Идут загрузки: окно списка не перезапрашиваем, но выбор сверяем с тем, что уже лежит.
            await SyncSelectionAsync();
            return;
        }

        string? failure = null;
        try
        {
            await _index.RefreshAsync(Wizard.Client, Wizard.Token);
        }
        catch (OperationCanceledException) when (Wizard.Token.IsCancellationRequested)
        {
            return;
        }
        catch (Exception e)
        {
            failure = e.Message;
        }

        if (_disposed || version != _loadVersion || Wizard.Token.IsCancellationRequested) return;

        // Ошибку задаём после выбора: валидация сбрасывает StepError.
        await SyncSelectionAsync();
        if (_disposed || version != _loadVersion) return;

        StepError = failure is null ? null : $"Не удалось получить список файлов: {failure}";
        LoadMoreError = null;

        if (failure is not null)
        {
            Wizard.Toasts.Error("Список файлов не обновился", failure);
        }
    }

    /// <summary>
    /// Синхронизирует выбор с актуальным списком. Файл, которого нет в догруженных окнах, сначала
    /// проверяется у сервера по идентификатору: в правке канала так оказывается любой выбранный когда-то
    /// файл, и сбрасывать его только потому, что он не влез в первую страницу, нельзя.
    /// </summary>
    private async Task SyncSelectionAsync()
    {
        StorageFileItem? draft = Draft.File;
        StorageFileItem? row = draft is null ? null : _index.FindById(draft.Id);

        if (row is null && draft is not null)
        {
            (AdoptOutcome outcome, StorageFileItem? adopted) = await TryAdoptAsync(draft.Id);
            switch (outcome)
            {
                case AdoptOutcome.Adopted:
                    row = adopted;
                    break;
                case AdoptOutcome.Unknown:
                    // Связь не ответила - не знаем, жив файл или нет, и не трогаем выбор.
                    return;
            }
        }

        if (ReferenceEquals(row, Selected))
        {
            if (row is not null)
            {
                _index.Pin(row);
            }

            return;
        }

        if (row is null && Draft.File is { } gone)
        {
            Wizard.Toasts.Warning("Файл больше не доступен",
                $"«{gone.Name}» удалён из медиахранилища - выберите другой.");
        }

        Selected = row;
    }

    /// <summary>Принимает в список файл, которого нет в окнах, если сервер его ещё помнит.</summary>
    private async Task<(AdoptOutcome outcome, StorageFileItem? item)> TryAdoptAsync(Guid id)
    {
        UploadFileResponse? remote;
        try
        {
            remote = await Wizard.Client.GetStorageFileAsync(id, Wizard.Token);
        }
        catch (OperationCanceledException) when (Wizard.Token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return (AdoptOutcome.Unknown, null);
        }

        if (remote is null)
        {
            return (AdoptOutcome.Missing, null);
        }

        StorageFileItem item = await _index.AdoptAsync(remote, Wizard.Token);
        return (AdoptOutcome.Adopted, item);
    }

    /// <summary>Разбирает три случая проверки выбранного файла вне окон списка.</summary>
    private enum AdoptOutcome
    {
        /// <summary>Файл жив и принят в список.</summary>
        Adopted,

        /// <summary>Сервер о файле не знает - он удалён.</summary>
        Missing,

        /// <summary>Запрос не прошёл: о файле ничего не известно, выбор трогать нельзя.</summary>
        Unknown
    }

    /// <summary>Выбирает загруженный файл без перехода на следующий шаг.</summary>
    private void OnUploaded(object? sender, UploadCompletedEventArgs e)
    {
        Selected = e.File;
    }

    /// <summary>Ставит файлы в очередь с подтверждением дубликатов.</summary>
    private async Task AddAsync(IEnumerable<PickedFile> picked)
    {
        foreach (PickedFile file in picked)
        {
            StorageFileItem? duplicate = _index.FindDuplicate(file.Name, file.Length);
            if (duplicate is not null && !await UploadAgainAsync(duplicate))
            {
                Selected = duplicate;
                continue;
            }

            _queue.Enqueue(file);
        }
    }

    /// <summary>True - пользователь просит загрузить заново; «Отмена» означает «взять лежащий».</summary>
    private async Task<bool> UploadAgainAsync(StorageFileItem duplicate)
    {
        return await Wizard.Dialogs.ConfirmAsync("Файл уже есть",
            $"«{duplicate.Name}» уже в хранилище. Загрузить копию?\n\nОтмена — выбрать существующий файл.",
            "Загрузить копию", Wizard.Token);
    }

    /// <summary>Показывает превью выбранного файла: из кэша, из ответа загрузки или одним запросом.</summary>
    private void ShowPreview(StorageFileItem? item)
    {
        int version = ++_previewVersion;

        // Прошлый запрос некому показывать: без отмены он вернётся и перекроет новый выбор.
        CancelPreviewRequest();

        if (item is null)
        {
            Preview.Clear();
            return;
        }

        if (_previews.TryGetValue(item.Id, out IImage? cached))
        {
            Preview.Show(cached);
            return;
        }

        // Свежая загрузка уже принесла JPEG в ответе - спрашивать сервер не нужно.
        if (item.File.Thumbnail is { Length: > 0 } seed)
        {
            IImage? decoded = TryDecode(seed);
            if (decoded is not null)
            {
                CachePreview(item.Id, decoded);
                Preview.Show(decoded);
                return;
            }
        }

        Preview.BeginLoad();

        CancellationTokenSource request = CancellationTokenSource.CreateLinkedTokenSource(Wizard.Token);
        _previewRequest = request;
        _ = FetchPreviewAsync(item.Id, version, request.Token);
    }

    private async Task FetchPreviewAsync(Guid id, int version, CancellationToken ct)
    {
        byte[]? jpeg = null;
        string? failure = null;

        try
        {
            jpeg = await Wizard.Client.GetStorageThumbnailAsync(id, ct);
        }
        catch (OperationCanceledException)
        {
            return; // выбор сменился или мастер закрылся - показывать некому
        }
        catch (Exception e)
        {
            failure = e.Message;
        }

        try
        {
            await Wizard.Ui.InvokeAsync(() =>
            {
                if (_disposed || version != _previewVersion)
                {
                    return;
                }

                if (jpeg is { Length: > 0 })
                {
                    IImage? image = TryDecode(jpeg);
                    if (image is not null)
                    {
                        CachePreview(id, image);
                        Preview.Show(image);
                        return;
                    }
                }

                // 404 - штатный ответ эндпоинта: у файла просто нет превью-кадра.
                Preview.MarkUnavailable(failure);
            });
        }
        catch (ObjectDisposedException)
        {
            // Шаг закрылся, пока картинка шла: диспетчер её уже не примет.
        }
    }

    /// <summary>Декодирует JPEG с ограничением ширины: испорченный кадр - это «нет превью», а не падение шага.</summary>
    private static IImage? TryDecode(byte[] jpeg)
    {
        try
        {
            using MemoryStream stream = new(jpeg, writable: false);
            return Bitmap.DecodeToWidth(stream, PreviewDecodeWidth, BitmapInterpolationMode.LowQuality);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Держит последние просмотренные картинки: вернуться к предыдущему выбору должно мгновенно.</summary>
    private void CachePreview(Guid id, IImage image)
    {
        if (_previews.TryGetValue(id, out IImage? previous))
        {
            _previews[id] = image;
            Release(previous);
            return;
        }

        _previews[id] = image;
        _previewOrder.Enqueue(id);

        while (_previewOrder.Count > PreviewCacheSize)
        {
            Guid oldest = _previewOrder.Dequeue();
            if (_previews.TryGetValue(oldest, out IImage? evicted))
            {
                _previews.Remove(oldest);
                Release(evicted);
            }
        }
    }

    /// <summary>
    /// Отдаёт кадр нативной памяти: <see cref="Bitmap"/> держит пиксели за пределами кучи, и сборщик
    /// забирает их не тогда, когда запись исчезла из кэша, а когда до неё доберётся финализатор.
    /// </summary>
    /// <remarks>
    /// Показанную картинку не освобождает: вытеснение идёт до <see cref="SelectedFilePreview.Show"/>,
    /// и вытесненный кадр может оказаться тем, что сейчас на экране. Освобождать его - значит оставить
    /// панель с мёртвым источником на пару кадров дольше, чем она живёт.
    /// </remarks>
    private void Release(IImage image)
    {
        if (ReferenceEquals(image, Preview.Source))
        {
            return;
        }

        (image as IDisposable)?.Dispose();
    }

    private void CancelPreviewRequest()
    {
        CancellationTokenSource? request = _previewRequest;
        _previewRequest = null;

        if (request is null)
        {
            return;
        }

        request.Cancel();
        request.Dispose();
    }

    protected override string? ValidateStep() => Draft.ValidateSource();

    protected override void DisposeCore()
    {
        _disposed = true;
        ++_loadVersion;
        ++_previewVersion;
        CancelPreviewRequest();

        _index.PropertyChanged -= OnIndexChanged;
        _queue.Uploaded -= OnUploaded;

        // Кадры держат пиксели за пределами кучи: после закрытого мастера их некому показать,
        // а финализатор доберётся не сразу. Освобождается всё, кроме показанного - тот ещё может
        // быть на экране в последний кадр перед закрытием.
        foreach (KeyValuePair<Guid, IImage> entry in _previews)
        {
            Release(entry.Value);
        }

        _previews.Clear();
        _previewOrder.Clear();

        // Закрытие мастера отменяет загрузки.
        _queue.Dispose();
    }
}
