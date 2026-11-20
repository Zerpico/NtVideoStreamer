using System.Collections.ObjectModel;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Core.Models.Storage;
using NtStreamer.Client.Ui.Services;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Ui.ViewModels.Pages;

/// <summary>
/// Медиахранилище сервера: список файлов (формат/битрейт/длительность), загрузка нового файла
/// и удаление с подтверждением. Развернуть можно один файл - показываются его дорожки.
/// Загрузки идут очередью (не более <see cref="MaxParallelUploads"/> одновременно) с прогрессом,
/// отменой и повтором.
/// </summary>
public sealed partial class StorageViewModel : ServerPageViewModel
{
    /// <summary>Page key: registration, menu icon (MainView.axaml), links.</summary>
    public const string PageKey = "storage";

    /// <summary>How many files are uploaded at the same time; the rest wait in the queue.</summary>
    private const int MaxParallelUploads = 3;

    /// <summary>How long a finished (successful) upload stays in the queue before it is removed.</summary>
    private static readonly TimeSpan CompletedUploadLifetime = TimeSpan.FromSeconds(4);

    private readonly SemaphoreSlim _uploadGate = new(MaxParallelUploads, MaxParallelUploads);
    private readonly IFilePicker _picker;
    private readonly IDialogService _dialogs;

    public StorageViewModel(IFilePicker picker, IDialogService dialogs)
    {
        _picker = picker;
        _dialogs = dialogs;
    }

    [ObservableProperty] public partial bool IsLoading { get; private set; }

    /// <summary>True while files are dragged over the page; highlights the drop zone.</summary>
    [ObservableProperty]
    public partial bool IsDropActive { get; private set; }

    public ObservableCollection<StorageFileItem> Files { get; } = new();

    /// <summary>Очередь загрузок: элементы не исчезают сами, их убирает пользователь.</summary>
    public ObservableCollection<StorageUploadItem> Uploads { get; } = new();

    /// <summary>Развёрнутый (выбранный) файл с деталями дорожек.</summary>
    [ObservableProperty]
    public partial StorageFileItem? Expanded { get; private set; }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        await LoadAsync(ActivationToken);
    }

    [RelayCommand]
    private void ToggleExpand(StorageFileItem item)
    {
        if (ReferenceEquals(Expanded, item))
        {
            item.IsExpanded = false;
            Expanded = null;
        }
        else
        {
            if (Expanded is { } previous)
            {
                previous.IsExpanded = false;
            }

            item.IsExpanded = true;
            Expanded = item;
        }
    }

    /// <summary>Delete the file after the user confirms it in a dialog.</summary>
    [RelayCommand]
    private async Task DeleteAsync(StorageFileItem item)
    {
        CancellationToken ct = ActivationToken;
        if (await _dialogs.ConfirmAsync(
                "Удалить файл",
                $"Удалить файл «{item.Name}»? Действие необратимо.",
                "Удалить",
                ct))
        {
            await DeleteConfirmedAsync(item, ct);
        }
    }

    /// <summary>Open the file picker and queue the selected files for upload.</summary>
    [RelayCommand]
    private async Task PickAndUploadAsync()
    {
        CancellationToken ct = ActivationToken;
        try
        {
            IReadOnlyList<PickedFile> files = await _picker.PickMultipleAsync(ct);
            if (ct.IsCancellationRequested)
                return;

            foreach (PickedFile file in files)
            {
                EnqueueUpload(file.Name, file.Length, file.OpenAsync);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e)
        {
            Notifications.Error("Не удалось прочитать файл", e.Message);
        }
    }

    /// <summary>Highlight the drop zone and accept the drag while files are dragged over the page.</summary>
    [RelayCommand]
    private void DragOver(DragEventArgs e)
    {
        var hasFiles = e.DataTransfer.Contains(DataFormat.File);
        e.DragEffects = hasFiles ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
        IsDropActive = hasFiles;
    }

    /// <summary>Clear the drop highlight when the drag leaves the page.</summary>
    [RelayCommand]
    private void DragLeave(DragEventArgs e)
    {
        e.Handled = true;
        IsDropActive = false;
    }

    /// <summary>Queue the files dropped onto the page.</summary>
    [RelayCommand]
    private void Drop(DragEventArgs e)
    {
        e.Handled = true;
        IsDropActive = false;

        IStorageItem[]? files = e.DataTransfer.TryGetFiles();
        if (files is null)
        {
            return;
        }

        foreach (IStorageFile file in files.OfType<IStorageFile>())
        {
            var picked = AvaloniaFilePicker.ToPickedFile(file);
            EnqueueUpload(picked.Name, picked.Length, picked.OpenAsync);
        }
    }

    /// <summary>Поставить файл в очередь загрузки. Открыватель потока вызывается заново на каждый запуск (для повтора).</summary>
    public void EnqueueUpload(string fileName, long length, Func<CancellationToken, Task<Stream>> openAsync)
    {
        var item = new StorageUploadItem(fileName, length, openAsync);
        Uploads.Insert(0, item);
        _ = RunUploadAsync(item);
    }

    [RelayCommand]
    private void CancelUpload(StorageUploadItem item)
    {
        item.RequestCancel();
    }

    [RelayCommand]
    private void RetryUpload(StorageUploadItem item)
    {
        if (item.IsActive)
        {
            return;
        }

        item.MarkQueued();
        _ = RunUploadAsync(item);
    }

    [RelayCommand]
    private void RemoveUpload(StorageUploadItem item)
    {
        item.RequestCancel();
        Uploads.Remove(item);
    }

    [RelayCommand]
    private void ClearFinishedUploads()
    {
        foreach (StorageUploadItem item in Uploads.Where(u => u.IsFinished).ToArray())
        {
            Uploads.Remove(item);
        }
    }

    private async Task RunUploadAsync(StorageUploadItem item)
    {
        CancellationToken ct = item.Cancellation.Token;
        var acquired = false;

        try
        {
            await _uploadGate.WaitAsync(ct);
            acquired = true;

            item.MarkRunning();

            await using Stream stream = await item.OpenAsync(ct);
            if (item.Length <= 0 && stream.CanSeek)
            {
                item.Length = stream.Length;
            }

            // Created on the UI thread, so its callbacks run on the UI thread too.
            var progress = new Progress<double>(item.ReportProgress);
            UploadFileResponse uploaded =
                await Api.Client.UploadStorageFileAsync(item.Name, stream, item.Length, progress, ct);

            item.MarkCompleted();
            MergeUploadedFile(uploaded);
            Notifications.Success("Файл загружен", item.Name);
            _ = RemoveCompletedAfterDelayAsync(item);
        }
        catch (OperationCanceledException)
        {
            item.MarkCanceled();
            Notifications.Warning("Загрузка отменена", item.Name);
        }
        catch (Exception e)
        {
            item.MarkFailed(e.Message);
            Notifications.Error("Не удалось загрузить файл", $"{item.Name}: {e.Message}");
        }
        finally
        {
            if (acquired)
            {
                _uploadGate.Release();
            }
        }
    }

    /// <summary>Убирает успешно завершённую загрузку из очереди через небольшую паузу (чтобы успеть увидеть «Готово»).</summary>
    private async Task RemoveCompletedAfterDelayAsync(StorageUploadItem item)
    {
        await Task.Delay(CompletedUploadLifetime);
        // Continues on the UI thread (the caller runs on it), so touching the collection is safe.
        Uploads.Remove(item);
    }

    private void MergeUploadedFile(UploadFileResponse uploaded)
    {
        if (Files.FirstOrDefault(f => f.Id == uploaded.Id) is { } existing)
        {
            existing.Update(uploaded);
        }
        else
        {
            Files.Insert(0, new StorageFileItem(uploaded));
        }

        StorageFileItem target = Files.First(f => f.Id == uploaded.Id);
        if (Expanded is { } previous)
        {
            previous.IsExpanded = false;
        }

        target.IsExpanded = true;
        Expanded = target;
    }

    protected override async Task OnActivatedAsync(CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken);
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        IsLoading = true;
        try
        {
            IReadOnlyList<UploadFileResponse> files = await Api.Client.GetStorageFilesAsync(ct);
            if (ct.IsCancellationRequested)
                return;

            var byId = files.ToDictionary(f => f.Id);
            foreach (StorageFileItem item in Files.ToArray())
            {
                if (!byId.ContainsKey(item.Id))
                {
                    Files.Remove(item);
                }
            }

            foreach (UploadFileResponse file in files)
            {
                if (Files.FirstOrDefault(f => f.Id == file.Id) is { } existing)
                {
                    existing.Update(file);
                }
                else
                {
                    Files.Add(new StorageFileItem(file));
                }
            }

            if (Expanded is { } expanded && !Files.Contains(expanded))
            {
                Expanded = null;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            Notifications.Error("Не удалось загрузить список файлов", e.Message);
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task DeleteConfirmedAsync(StorageFileItem item, CancellationToken ct)
    {
        try
        {
            var removed = await Api.Client.DeleteStorageFileAsync(item.Id, ct);
            if (ct.IsCancellationRequested)
                return;

            if (removed)
            {
                Files.Remove(item);
                if (Expanded == item)
                {
                    Expanded = null;
                }

                Notifications.Success("Файл удалён", item.Name);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            Notifications.Error("Не удалось удалить файл", e.Message);
        }
    }
}
