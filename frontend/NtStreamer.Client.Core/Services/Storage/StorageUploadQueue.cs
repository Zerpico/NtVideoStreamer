using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Core.Models.Storage;
using NtStreamer.SDK;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Core.Services.Storage;

/// <summary>Успешная загрузка: файл уже в <see cref="StorageFileIndex"/>, подписчик решает, что с ним делать.</summary>
public sealed class UploadCompletedEventArgs(StorageFileItem file, StorageUploadItem upload, UploadFileResponse response)
    : EventArgs
{
    /// <summary>Запись файла в списке хранилища (уже на своём месте).</summary>
    public StorageFileItem File { get; } = file;

    /// <summary>Элемент очереди, которым файл загружен.</summary>
    public StorageUploadItem Upload { get; } = upload;

    /// <summary>
    /// Сырой ответ хранилища. В нём есть <see cref="UploadFileResponse.Thumbnail"/> - превью, которого
    /// в списке файлов нет, так что показывать его можно, не делая дополнительного запроса.
    /// </summary>
    public UploadFileResponse Response { get; } = response;
}

/// <summary>
/// Очередь загрузки файлов в медиахранилище: не более <c>maxParallel</c> одновременно, прогресс,
/// отмена и повтор на месте. Успешно загруженный файл вливается в <see cref="StorageFileIndex"/> и
/// остаётся видимым в очереди ещё <see cref="CompletedLifetime"/>, чтобы пользователь успел увидеть
/// «Готово»; ошибки и отмены остаются, пока их не уберёт пользователь.
/// <para>
/// Никакого выбора файла и знаний об интерфейсе здесь нет: страница решает, что делать с
/// <see cref="Uploaded"/> (мастер канала - выбрать загруженный, хранилище - развернуть его).
/// </para>
/// </summary>
/// <remarks>
/// Все изменения состояния элементов, коллекций и событий идут через <see cref="IUiDispatcher"/>, поэтому
/// очередь переживает продолжение на потоке пула после <c>await</c>.
/// </remarks>
public sealed partial class StorageUploadQueue : ObservableObject, IDisposable
{
    /// <summary>Сколько времени завершённая загрузка висит в очереди.</summary>
    public static readonly TimeSpan CompletedLifetime = TimeSpan.FromSeconds(4);

    /// <summary>Минимальный шаг прогресса, ради которого стоит будить UI: чаще 1% отчёт не нужен.</summary>
    private const double ProgressStep = 0.01;

    private readonly StorageFileIndex _index;
    private readonly INtStreamerClient _client;
    private readonly IUiDispatcher _ui;
    private readonly INotificationCenter _notifications;
    private readonly SemaphoreSlim _gate;
    private readonly CancellationTokenSource _disposal = new();

    /// <param name="index">Список хранилища, куда вливаются загруженные файлы.</param>
    /// <param name="client">Клиент сервера текущего скоупа.</param>
    /// <param name="ui">Диспетчер потока UI.</param>
    /// <param name="notifications">Центр уведомлений: тосты об успехе и ошибках загрузки.</param>
    /// <param name="maxParallel">Сколько файлов грузить одновременно (хранилище - 3, мастер канала - 2).</param>
    public StorageUploadQueue(StorageFileIndex index, INtStreamerClient client, IUiDispatcher ui,
        INotificationCenter notifications, int maxParallel = 3)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(ui);
        ArgumentNullException.ThrowIfNull(notifications);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxParallel, 1);

        _index = index;
        _client = client;
        _ui = ui;
        _notifications = notifications;
        _gate = new SemaphoreSlim(maxParallel, maxParallel);
    }

    /// <summary>Элементы очереди: новые сверху. Успешные исчезают сами, остальные - по руке.</summary>
    public ObservableCollection<StorageUploadItem> Items { get; } = new();

    /// <summary>Хотя бы одна загрузка в работе или в ожидании.</summary>
    [ObservableProperty]
    public partial bool IsBusy { get; private set; }

    /// <summary>Файл загружен и уже в списке хранилища.</summary>
    public event EventHandler<UploadCompletedEventArgs>? Uploaded;

    /// <summary>Ставит выбранный пользователем файл в очередь и запускает загрузку.</summary>
    public void Enqueue(PickedFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        Enqueue(file.Name, file.Length, file.OpenAsync);
    }

    /// <summary>
    /// Ставит файл в очередь. <paramref name="openAsync"/> вызывается заново на каждый запуск, поэтому
    /// неудачную загрузку можно повторить, не переспрашивая пользователя.
    /// </summary>
    /// <remarks>Вызывать из обработчика пользователя (потока UI): элемент появляется сразу.</remarks>
    public void Enqueue(string name, long length, Func<CancellationToken, Task<Stream>> openAsync)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(openAsync);
        ObjectDisposedException.ThrowIf(_disposal.IsCancellationRequested, this);

        var item = new StorageUploadItem(name, length, openAsync);
        Items.Insert(0, item);
        IsBusy = true;
        _ = RunAsync(item);
    }

    /// <summary>Отменяет загрузку (элемент остаётся в очереди с пометкой «Отменено»). </summary>
    public void Cancel(StorageUploadItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        item.RequestCancel();
    }

    /// <summary>Отменяет всё, что не успело закончиться - уход со страницы или из мастера.</summary>
    public void CancelAll()
    {
        foreach (StorageUploadItem item in Items.ToArray())
        {
            if (item.IsActive)
            {
                item.RequestCancel();
            }
        }
    }

    /// <summary>Возвращает отменённую или упавшую загрузку в очередь.</summary>
    public void Retry(StorageUploadItem item)
    {
        ArgumentNullException.ThrowIfNull(item);

        if (item.IsActive || _disposal.IsCancellationRequested)
        {
            return;
        }

        item.MarkQueued();
        IsBusy = true;
        _ = RunAsync(item);
    }

    /// <summary>Убирает элемент из очереди, отменив его, если он ещё идёт.</summary>
    public void Remove(StorageUploadItem item)
    {
        ArgumentNullException.ThrowIfNull(item);

        item.RequestCancel();
        Items.Remove(item);
        IsBusy = Items.Any(static i => i.IsActive);
    }

    /// <summary>Убирает все закончившиеся элементы (успех, ошибка, отмена).</summary>
    public void ClearFinished()
    {
        foreach (StorageUploadItem item in Items.Where(static i => i.IsFinished).ToArray())
        {
            Items.Remove(item);
        }
    }

    /// <summary>Отменяет идущие загрузки и запрещает ставить новые.</summary>
    /// <remarks>
    /// Семафор не освобождается: идущие загрузки могут ждать в нём, и <c>ObjectDisposedException</c>
    /// вместо отмены добавил бы шум в логи. Он небольшой и живёт столько же, сколько очередь.
    /// </remarks>
    public void Dispose()
    {
        if (_disposal.IsCancellationRequested)
        {
            return;
        }

        CancelAll();
        _disposal.Cancel();
        _disposal.Dispose();
    }

    private async Task RunAsync(StorageUploadItem item)
    {
        CancellationToken ct = item.Cancellation.Token;
        bool acquired = false;

        try
        {
            await _gate.WaitAsync(ct);
            acquired = true;

            await _ui.InvokeAsync(item.MarkRunning);

            await using Stream stream = await item.OpenAsync(ct);
            if (item.Length <= 0 && stream.CanSeek)
            {
                long length = stream.Length;
                await _ui.InvokeAsync(() => item.Length = length);
            }

            UploadFileResponse uploaded = await _client.UploadStorageFileAsync(
                item.Name, stream, item.Length, new UiProgress(_ui, item, ProgressStep), ct);

            StorageFileItem merged = await _index.MergeAsync(uploaded, ct);
            await _ui.InvokeAsync(() =>
            {
                item.MarkCompleted();
                _notifications.Success("Файл загружен", item.Name);
                Uploaded?.Invoke(this, new UploadCompletedEventArgs(merged, item, uploaded));
            });

            _ = AutoRemoveAsync(item);
        }
        catch (OperationCanceledException)
        {
            await _ui.InvokeAsync(() =>
            {
                item.MarkCanceled();
                _notifications.Warning("Загрузка отменена", item.Name);
            });
        }
        catch (Exception e)
        {
            // При остановке страницы отмена может прийти как ObjectDisposedException - не пугать пользователя.
            if (_disposal.IsCancellationRequested)
            {
                return;
            }

            await _ui.InvokeAsync(() =>
            {
                item.MarkFailed(e.Message);
                _notifications.Error("Не удалось загрузить файл", $"{item.Name}: {e.Message}");
            });
        }
        finally
        {
            if (acquired && !_disposal.IsCancellationRequested)
            {
                _gate.Release();
            }

            if (!_disposal.IsCancellationRequested)
            {
                await _ui.InvokeAsync(() => IsBusy = Items.Any(static i => i.IsActive));
            }
        }
    }

    /// <summary>Показывает «Готово» несколько секунд и убирает элемент.</summary>
    private async Task AutoRemoveAsync(StorageUploadItem item)
    {
        try
        {
            await Task.Delay(CompletedLifetime, _disposal.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        await _ui.InvokeAsync(() => Items.Remove(item));
    }

    /// <summary>Отчёт о прогрессе, который будит UI не чаще, чем раз в <see cref="ProgressStep"/>.</summary>
    private sealed class UiProgress(IUiDispatcher ui, StorageUploadItem item, double step) : IProgress<double>
    {
        private double _reported = -1;

        public void Report(double value)
        {
            double fraction = Math.Clamp(value, 0d, 1d);
            if (fraction < 1d && Math.Abs(fraction - _reported) < step)
            {
                return;
            }

            _reported = fraction;
            _ = ui.InvokeAsync(() => item.ReportProgress(fraction));
        }
    }
}
