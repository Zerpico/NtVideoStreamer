using Avalonia.Input;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Core.Models.Storage;
using NtStreamer.Client.Core.Services.Storage;
using NtStreamer.Client.Ui.Services;

namespace NtStreamer.Client.Ui.ViewModels.Pages.ChannelWizard;

/// <summary>
/// Шаг файла: взять готовый из медиахранилища или загрузить свой. Выбор один - источник канала это
/// один файл, - поэтому список здесь сжат до строки «имя · формат · битрейт», а не развёрнут в
/// карточки со дорожками, как на странице хранилища.
/// </summary>
/// <remarks>
/// <para>
/// Список и загрузка живут у шага (<see cref="StorageFileIndex"/>, <see cref="StorageUploadQueue"/>),
/// а не у страницы: шаг создаётся один раз и переживает ходьбу назад, поэтому недогруженные файлы не
/// бросаются при смене шага, а освобождаются вместе с мастером (<see cref="DisposeCore"/>).
/// </para>
/// <para>
/// <see cref="Draft"/>.File хранит строку именно списка - тот же объект, что и <see cref="Selected"/>,
/// иначе привязка ListBox не узнала бы выбранный файл и подсветка пропадала бы при возврате на шаг.
/// </para>
/// </remarks>
public sealed partial class FileSourceStepViewModel : WizardStepViewModel
{
    /// <summary>
    /// Сколько файлов грузить одновременно. Меньше, чем на странице хранилища: мастер - короткий
    /// проход, и оттягивать канал связи на несколько больших загрузок ему незачем.
    /// </summary>
    private const int MaxParallelUploads = 2;

    private readonly StorageFileIndex _index;
    private readonly StorageUploadQueue _queue;

    public FileSourceStepViewModel(ChannelWizardViewModel wizard)
        : base(wizard)
    {
        // Клиент и центр уведомлений мастеру уже подключил (шаги строятся после PrepareAsync), так что
        // очередь живёт с самого создания шага, а не с первого входа на него.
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

    /// <summary>Обновить список хранилища.</summary>
    [RelayCommand]
    private Task RefreshAsync() => LoadAsync();

    /// <summary>Выбрать один файл через системный выборщик: второй выбор источнику канала не нужен.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task PickAsync()
    {
        PickedFile? picked = await Wizard.Picker.PickSingleAsync(Wizard.Token);
        if (picked is not null)
        {
            await AddAsync([picked]);
        }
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
    /// Тянет список хранилища. Во время загрузок - нет: снимок, снятый до их конца, свежих файлов не
    /// содержит, и <c>StorageFileIndex</c> убрал бы их из списка вместе с выбором.
    /// </summary>
    private async Task LoadAsync()
    {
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

        // Порядок важен: смена выбора перепроверяет шаг и сам пишет StepError из ValidateStep, поэтому
        // о несвежем списке говорим последним - иначе отметка файла стёрла бы эту полосу.
        SyncSelection();
        StepError = failure is null ? null : $"Не удалось получить список файлов: {failure}";

        // И тостом: полоса живёт до следующей проверки шага, а список за это время вполне может
        // остаться прежним - работать с ним можно, просто он не свежий.
        if (failure is not null)
        {
            Wizard.Toasts.Error("Список файлов не обновился", failure);
        }
    }

    /// <summary>
    /// Наводит соответствие между черновиком и списком: файл черновика либо становится выделенной
    /// строкой (тогда черновик принимает сам объект строки), либо исчезает из выбора - когда таких
    /// записей в хранилище уже нет.
    /// </summary>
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

    /// <summary>
    /// Загруженный файл становится выбранным: его тащили сюда именно как источник канала. Когда партия
    /// кончается (в очереди не осталось активных), шаг считается пройденным и мастер идёт дальше;
    /// посреди загрузки - нет, прыгать со шага без руки пользователя раздражает.
    /// </summary>
    private void OnUploaded(object? sender, UploadCompletedEventArgs e)
    {
        Selected = e.File;

        if (!_queue.Items.Any(static i => i.IsActive))
        {
            _ = Wizard.MoveNextAsync(this);
        }
    }

    /// <summary>
    /// Ставит файлы в очередь загрузки, спрашивая про те, что уже лежат в хранилище. Хранилище не
    /// дедуплицирует: вторая загрузка того же файла создаёт вторую запись с новым идентификатором.
    /// </summary>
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
        return await Wizard.Dialogs.ConfirmAsync("Такой файл уже в хранилище",
            $"«{duplicate.Name}» ({duplicate.SizeDisplay}, загружен {duplicate.UploadDateDisplay}) уже есть "
            + "в медиахранилище. Загрузка создаст вторую запись того же файла - с другим идентификатором.\n\n"
            + "«Загрузить ещё раз» - новая запись. «Отмена» - взять уже лежащий файл.",
            "Загрузить ещё раз", Wizard.Token);
    }

    protected override string? ValidateStep() => Draft.ValidateSource();

    protected override void DisposeCore()
    {
        _queue.Uploaded -= OnUploaded;

        // Отменяет недогруженные файлы: мастер закрыт, и загрузка, результат которой некому забрать,
        // осталась бы висеть на канале до конца файла.
        _queue.Dispose();
    }
}
