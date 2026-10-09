using Avalonia.Input;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Core.Models.Storage;
using NtStreamer.Client.Core.Services.Storage;
using NtStreamer.Client.Ui.Services;

namespace NtStreamer.Client.Ui.ViewModels.Pages.ChannelWizard;

/// <summary>Выбор файла из хранилища и загрузка новых.</summary>
/// <remarks>
/// Очередь живёт до закрытия мастера. Черновик хранит объект списка для сохранения выделения.
/// </remarks>
public sealed partial class FileSourceStepViewModel : WizardStepViewModel
{
    /// <summary>Не более трёх загрузок одновременно, как на странице медиахранилища.</summary>
    private const int MaxParallelUploads = 3;

    private readonly StorageFileIndex _index;
    private readonly StorageUploadQueue _queue;
    private bool _disposed;
    private int _loadVersion;

    public FileSourceStepViewModel(ChannelWizardViewModel wizard)
        : base(wizard)
    {
        // Клиент доступен после PrepareAsync.
        _index = new StorageFileIndex(wizard.Ui);
        _queue = new StorageUploadQueue(_index, wizard.Client, wizard.Ui, wizard.Toasts, MaxParallelUploads);
        _queue.Uploaded += OnUploaded;
    }

    public override string Title => "Файл";

    /// <summary>Список хранилища: порядок (новые сверху), <c>IsLoading</c>, <c>IsEmpty</c>.</summary>
    public StorageFileIndex Index => _index;

    /// <summary>Очередь загрузок этого шага: прогресс, отмена, повтор на месте.</summary>
    public StorageUploadQueue Queue => _queue;

    /// <summary>Файлы перетаскиваются на шаг; зона подсвечивается, пока они над ней.</summary>
    [ObservableProperty]
    public partial bool IsDropActive { get; private set; }

    /// <summary>Выделенная строка списка; назначение сразу пишет файл в черновик.</summary>
    [ObservableProperty]
    public partial StorageFileItem? Selected { get; set; }

    partial void OnSelectedChanged(StorageFileItem? value)
    {
        Draft.File = value;

        // Полоса «выберите файл» уходит, как только выбор появился, - не дожидаясь «Далее».
        Validate();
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

    /// <summary>Обновляет список вне загрузок, чтобы не потерять новые файлы.</summary>
    private async Task LoadAsync()
    {
        if (_disposed) return;
        int version = ++_loadVersion;
        if (_queue.IsBusy)
        {
            SyncSelection();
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
        SyncSelection();
        StepError = failure is null ? null : $"Не удалось получить список файлов: {failure}";

        if (failure is not null)
        {
            Wizard.Toasts.Error("Список файлов не обновился", failure);
        }
    }

    /// <summary>Синхронизирует выбор с актуальным списком.</summary>
    private void SyncSelection()
    {
        StorageFileItem? row = Draft.File is { } current ? _index.FindById(current.Id) : null;
        if (ReferenceEquals(row, Selected))
        {
            return;
        }

        if (row is null && Draft.File is { } gone)
        {
            Wizard.Toasts.Warning("Файл больше не доступен",
                $"«{gone.Name}» удалён из медиахранилища - выберите другой.");
        }

        Selected = row;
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

    protected override string? ValidateStep() => Draft.ValidateSource();

    protected override void DisposeCore()
    {
        _disposed = true;
        ++_loadVersion;
        _queue.Uploaded -= OnUploaded;

        // Закрытие мастера отменяет загрузки.
        _queue.Dispose();
    }
}
