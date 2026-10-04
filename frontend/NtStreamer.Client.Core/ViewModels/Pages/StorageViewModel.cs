using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NtStreamer.Client.Core.Models;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Core.ViewModels.Pages;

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

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    public ObservableCollection<StorageFileItem> Files { get; } = new();

    /// <summary>Очередь загрузок: элементы не исчезают сами, их убирает пользователь.</summary>
    public ObservableCollection<StorageUploadItem> Uploads { get; } = new();

    /// <summary>Развёрнутый (выбранный) файл с деталями дорожек.</summary>
    [ObservableProperty]
    public partial StorageFileItem? Expanded { get; private set; }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync(CancellationToken.None);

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
                previous.IsExpanded = false;
            item.IsExpanded = true;
            Expanded = item;
        }
    }

    /// <summary>Запрос удаления: вью показывает подтверждение и вызывает принятое действие.</summary>
    [RelayCommand]
    private void Delete(StorageFileItem item) =>
        RequestConfirmation(
            "Удалить файл",
            $"Удалить файл «{item.Name}»? Действие необратимо.",
            "Удалить",
            () => DeleteConfirmedAsync(item));

    /// <summary>Поставить файл в очередь загрузки. Открыватель потока вызывается заново на каждый запуск (для повтора).</summary>
    public void EnqueueUpload(string fileName, long length, Func<CancellationToken, Task<Stream>> openAsync)
    {
        var item = new StorageUploadItem(fileName, length, openAsync);
        Uploads.Insert(0, item);
        _ = RunUploadAsync(item);
    }

    [RelayCommand]
    private void CancelUpload(StorageUploadItem item) => item.RequestCancel();

    [RelayCommand]
    private void RetryUpload(StorageUploadItem item)
    {
        if (item.IsActive)
            return;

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
        foreach (var item in Uploads.Where(u => u.IsFinished).ToArray())
            Uploads.Remove(item);
    }

    private async Task RunUploadAsync(StorageUploadItem item)
    {
        var ct = item.Cancellation.Token;
        var acquired = false;

        try
        {
            await _uploadGate.WaitAsync(ct);
            acquired = true;

            item.MarkRunning();

            await using var stream = await item.OpenAsync(ct);
            if (item.Length <= 0 && stream.CanSeek)
                item.Length = stream.Length;

            // Created on the UI thread, so its callbacks run on the UI thread too.
            var progress = new Progress<double>(item.ReportProgress);
            var uploaded = await Api.Client.UploadStorageFileAsync(item.Name, stream, item.Length, progress, ct);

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
                _uploadGate.Release();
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
            existing.Update(uploaded);
        else
            Files.Insert(0, new StorageFileItem(uploaded));

        var target = Files.First(f => f.Id == uploaded.Id);
        if (Expanded is { } previous)
            previous.IsExpanded = false;
        target.IsExpanded = true;
        Expanded = target;
    }

    /// <summary>Ошибка выбора/чтения файла (вызывается из UI после неудачного file picker).</summary>
    public void ReportFileReadError(string message) => Notifications.Error("Не удалось прочитать файл", message);

    protected override async Task OnActivatedAsync(CancellationToken cancellationToken) => await LoadAsync(cancellationToken);

    private async Task LoadAsync(CancellationToken ct)
    {
        IsLoading = true;
        try
        {
            var files = await Api.Client.GetStorageFilesAsync(ct);

            var byId = files.ToDictionary(f => f.Id);
            foreach (var item in Files.ToArray())
                if (!byId.ContainsKey(item.Id))
                    Files.Remove(item);

            foreach (var file in files)
            {
                if (Files.FirstOrDefault(f => f.Id == file.Id) is { } existing)
                    existing.Update(file);
                else
                    Files.Add(new StorageFileItem(file));
            }

            if (Expanded is { } expanded && !Files.Contains(expanded))
                Expanded = null;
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

    private async void DeleteConfirmedAsync(StorageFileItem item)
    {
        try
        {
            var removed = await Api.Client.DeleteStorageFileAsync(item.Id);
            if (removed)
            {
                Files.Remove(item);
                if (Expanded == item)
                    Expanded = null;
                Notifications.Success("Файл удалён", item.Name);
            }
        }
        catch (Exception e)
        {
            Notifications.Error("Не удалось удалить файл", e.Message);
        }
    }
}