using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Core.Models.Channels;
using NtStreamer.SDK;

namespace NtStreamer.Client.Ui.ViewModels.Pages.ChannelWizard;

/// <summary> Каркас мастера создания/редактирования канала </summary>
public abstract partial class ChannelWizardViewModel : ServerPageViewModel
{
    private readonly IDialogService _dialogs;
    private readonly IFilePicker _picker;
    private readonly IUiDispatcher _ui;
    private readonly Dictionary<string, WizardStepViewModel> _stepVms = new(StringComparer.Ordinal);

    /// <summary>Токен текущего показа страницы; шаги тянут данные по нему.</summary>
    private CancellationToken _ct;

    /// <summary>Шаги собраны: до первой сборки смена типа источника не должна ничего пересобирать.</summary>
    private bool _stepsReady;

    private bool _moving;

    protected ChannelWizardViewModel(ISourceTypeCatalog catalog, IDialogService dialogs, IFilePicker picker,
        IUiDispatcher ui)
    {
        Catalog = catalog;
        _dialogs = dialogs;
        _picker = picker;
        _ui = ui;
        Draft.PropertyChanged += OnDraftPropertyChanged;
        Draft.FileSource.PropertyChanged += OnSourceDraftPropertyChanged;
        Draft.Generator.PropertyChanged += OnSourceDraftPropertyChanged;
        // Перекодирование вложено в черновик файла и само о себе не докладывает: подписка отдельная.
        Draft.FileSource.Transcode.PropertyChanged += OnSourceDraftPropertyChanged;
    }

    /// <summary>Каталог типов источника: порядок карточек и их подписи.</summary>
    internal ISourceTypeCatalog Catalog { get; }

    /// <summary>
    /// Клиент сервера этого захода. Шаги создаёт мастер, а не контейнер, и <see cref="PageViewModel.Api"/>
    /// подключается уже после конструктора, поэтому шаги берут клиент отсюда и пользуются им в
    /// <see cref="WizardStepViewModel.OnEnterAsync"/>.
    /// </summary>
    internal INtStreamerClient Client => Api.Client;

    /// <summary>Тосты того же сервера: загрузка файла сообщает о себе в общем центре уведомлений.</summary>
    internal INotificationCenter Toasts => Notifications;

    /// <summary>Поток UI: очереди загрузки и списки хранилища меняют состояние только через него.</summary>
    internal IUiDispatcher Ui => _ui;

    /// <summary>Системный выбор файлов через кликабельную зону загрузки шага источника.</summary>
    internal IFilePicker Picker => _picker;

    /// <summary>Диалоги подтверждения (повторная загрузка уже лежащего файла).</summary>
    internal IDialogService Dialogs => _dialogs;

    /// <summary>Токен показа мастера: всё, что шаг тянет с сервера, отменяется вместе с ним.</summary>
    internal CancellationToken Token => _ct;

    /// <summary>Черновик канала - общие данные всех шагов.</summary>
    public ChannelDraft Draft { get; } = new();

    /// <summary>Версия сервера этого захода; null, если её не удалось узнать.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SupportsRelativeSize))]
    [NotifyPropertyChangedFor(nameof(SupportsRateControl))]
    public partial Version? ServerVersion { get; private set; }

    /// <summary>Понимает ли сервер размер кадра дробями. Неизвестная версия - «не понимает»:
    /// скрытое управление лучше настройки, которую старый сервер поймёт неверно.</summary>
    public bool SupportsRelativeSize => ServerFeatures.SupportsRelativeSizes(ServerVersion);

    /// <summary>Принимает ли сервер потолок битрейта и качество - те же правила с версией.</summary>
    public bool SupportsRateControl => ServerFeatures.SupportsRateControl(ServerVersion);

    /// <summary>Что этот сервер понимает в перекодировании: по нему <see cref="ChannelDraft.BuildSourceConfig"/>
    /// складывает намерение в контракт.</summary>
    public ServerTranscodeSupport TranscodeSupport => new(SupportsRelativeSize, SupportsRateControl);

    /// <summary>Шаги в текущем составе; хлебные крошки берут этот список целиком.</summary>
    public IReadOnlyList<WizardStep> Steps { get; private set; } = [];

    /// <summary>Текущий шаг; null, пока мастер не открыт.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CurrentIndex))]
    [NotifyPropertyChangedFor(nameof(IsFirstStep))]
    [NotifyPropertyChangedFor(nameof(IsLastStep))]
    [NotifyPropertyChangedFor(nameof(ProgressPercent))]
    public partial WizardStep? Current { get; private set; }

    /// <summary>Содержимое текущего шага для <c>TransitioningContentControl</c>.</summary>
    [ObservableProperty]
    public partial WizardStepViewModel? Step { get; private set; }

    /// <summary>Идём назад - мастер включает обратную анимацию перехода.</summary>
    [ObservableProperty]
    public partial bool IsMovingBack { get; private set; }

    /// <summary>Идёт отправка на сервер: кнопки блокируются, прогресс становится неопределённым.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanMove))]
    [NotifyPropertyChangedFor(nameof(SubmitLabel))]
    public partial bool IsBusy { get; private set; }

    /// <summary>Дальний шаг, на который пускают крошки: вперёд только через «Далее», проверив текущий.</summary>
    [ObservableProperty]
    public partial int MaxReached { get; private set; }

    public int CurrentIndex => Current is null ? -1 : IndexOfKey(Current.Key);

    public bool IsFirstStep => CurrentIndex <= 0;

    public bool IsLastStep => CurrentIndex >= 0 && CurrentIndex == Steps.Count - 1;

    /// <summary>Заполненность пути в процентах: номер шага плюс один, делённый на число шагов.</summary>
    public double ProgressPercent => Steps.Count == 0 ? 0 : 100.0 * (CurrentIndex + 1) / Steps.Count;

    /// <summary>Пока идёт отправка, по шагам не ходят.</summary>
    public bool CanMove => !IsBusy && !_moving;

    partial void OnIsBusyChanged(bool value)
    {
        UpdateStepStates();
    }

    private void UpdateStepStates()
    {
        for (var i = 0; i < Steps.Count; i++)
        {
            Steps[i].Number = i + 1;
            Steps[i].IsFirst = i == 0;
            Steps[i].IsLast = i == Steps.Count - 1;
            Steps[i].IsCurrent = i == CurrentIndex;
            Steps[i].IsAvailable = CanMove && i <= MaxReached;
        }
    }

    /// <summary>Отзывает проход вперёд, оставив текущий шаг доступным: данные, на которых держались
    /// проверки последующих шагов, изменились.</summary>
    private void InvalidateForwardNavigation()
    {
        MaxReached = Math.Max(0, CurrentIndex);
        UpdateStepStates();
    }

    /// <summary>Правка существующего канала, а не создание нового.</summary>
    public bool IsEditing => !Draft.IsNew;

    /// <summary>Подпись главной кнопки: «Создать канал» или «Сохранить».</summary>
    public string SubmitLabel => Draft.IsNew ? "Создать" : "Сохранить";

    /// <summary>
    /// Тип источника как значок в шапке - только в правке, где его не выбрать заново: смена типа молча
    /// теряет часть настроек, поэтому там он просто показывается.
    /// </summary>
    public string? SourceTypeBadge => HasSourceTypeStep ? null : Catalog.Find(Draft.Type)?.Title;

    /// <summary>
    /// Есть ли шаг выбора типа источника. В правке - нет: тип у канала уже есть, и менять его значит
    /// потерять перекодирование.
    /// </summary>
    protected virtual bool HasSourceTypeStep => true;

    /// <summary>Отправка черновика на сервер; успешный вызов сам уводит со страницы.</summary>
    protected abstract Task SubmitCoreAsync(CancellationToken cancellationToken);

    /// <summary>Подготовка перед первым шагом</summary>
    protected virtual Task PrepareAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    /// <summary>Состав шагов для текущего типа источника.</summary>
    protected virtual IReadOnlyList<WizardStep> BuildSteps()
    {
        var steps = new List<WizardStep>(4)
        {
            MakeStep(WizardStepKeys.Source, () => new SourceTypeStepViewModel(this, Catalog.Options))
        };

        if (Draft.Source?.Transcode is { } transcode)
        {
            steps.Add(MakeStep(WizardStepKeys.Transcoding, () => new TranscodeStepViewModel(this, transcode)));
        }

        steps.Add(MakeStep(WizardStepKeys.Identity, () => new IdentityStepViewModel(this)));
        steps.Add(MakeStep(WizardStepKeys.Review, () => new ReviewStepViewModel(this)));

        return steps;
    }

    protected override async Task OnActivatedAsync(CancellationToken cancellationToken)
    {
        _ct = cancellationToken;
        await PrepareAsync(cancellationToken);
        await ProbeServerAsync(cancellationToken);
        _stepsReady = true;
        RebuildSteps();
        await MoveToAsync(0, false);
    }

    /// <summary>
    /// Узнаёт версию сервера до сборки шагов: по ней шаг перекодирования решает, какие способы задать
    /// размер предлагать. Запрос не критичный - не узнали, считаем, что фичи нет.
    /// </summary>
    private async Task ProbeServerAsync(CancellationToken cancellationToken)
    {
        try
        {
            string version = (await Client.GetServerInfoAsync(cancellationToken)).Version;
            ServerVersion = Version.TryParse(version, out Version? parsed) ? parsed : null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            ServerVersion = null;
        }
    }

    protected override void OnDisposed()
    {
        Draft.PropertyChanged -= OnDraftPropertyChanged;
        Draft.FileSource.PropertyChanged -= OnSourceDraftPropertyChanged;
        Draft.Generator.PropertyChanged -= OnSourceDraftPropertyChanged;
        Draft.FileSource.Transcode.PropertyChanged -= OnSourceDraftPropertyChanged;
        foreach (WizardStepViewModel step in _stepVms.Values)
        {
            step.Dispose();
        }

        _stepVms.Clear();
    }

    protected WizardStep MakeStep(string key, Func<WizardStepViewModel> create)
    {
        if (!_stepVms.TryGetValue(key, out WizardStepViewModel? vm))
        {
            vm = create();
            _stepVms.Add(key, vm);
        }

        return new WizardStep(key, vm.Title, vm);
    }

    [RelayCommand]
    private async Task NextAsync()
    {
        if (!CanMove)
        {
            return;
        }

        Error = null;

        // Ошибки остаются на шаге "Далее" не пускает, пока шаг не пройден, и пользователь видит почему
        if (Current is null || IsLastStep || !Current.ViewModel.Validate())
        {
            return;
        }

        await MoveToAsync(CurrentIndex + 1, false);
    }

    [RelayCommand]
    private async Task BackAsync()
    {
        if (!IsFirstStep)
        {
            await MoveToAsync(CurrentIndex - 1, true);
        }
    }

    /// <summary>
    /// Клик по хлебной крошке: пускает только туда, что уже пройдено (вперёд - через «Далее»). Принимает
    /// сам шаг, а не его номер: крошка привязана к элементу списка, и номер в разметку тащить незачем.
    /// </summary>
    [RelayCommand]
    private async Task GoToStepAsync(WizardStep? step)
    {
        var index = step is null ? -1 : IndexOfKey(step.Key);
        if (!CanMove || index < 0 || index >= Steps.Count || index > MaxReached)
        {
            return;
        }

        // Посещённый шаг не считается проверенным: прыжок вперёд проверяет весь промежуток.
        for (var i = CurrentIndex; i >= 0 && i < index; i++)
        {
            if (!Steps[i].ViewModel.Validate())
            {
                await MoveToAsync(i, false);
                return;
            }
        }

        await MoveToAsync(index, index < CurrentIndex);
    }

    [RelayCommand]
    private async Task CancelAsync()
    {
        if (!CanMove)
        {
            return;
        }

        if (Draft.IsDirty)
        {
            var leave = await _dialogs.ConfirmAsync("Покинуть мастер?",
                "Введённое не сохранится - черновик канала будет потерян.", "Покинуть", _ct);
            if (!leave)
            {
                return;
            }
        }

        // Назад - если попали в мастер из списка; прямой заход по адресу уходит в список заменой.
        if (!Navigation.GoBack())
        {
            Navigation.ReplaceCurrent(ChannelsViewModel.PageKey);
        }
    }

    /// <summary>Отправка: проверяет все шаги и прыгает на первый непрошедший, а не отклоняет черновик молча.</summary>
    [RelayCommand]
    private async Task SubmitAsync()
    {
        if (!CanMove || !IsLastStep)
        {
            return;
        }

        Error = null;

        for (var i = 0; i < Steps.Count; i++)
        {
            if (!Steps[i].ViewModel.Validate())
            {
                await MoveToAsync(i, i < CurrentIndex);
                return;
            }
        }

        IsBusy = true;
        try
        {
            await SubmitCoreAsync(_ct);
        }
        catch (OperationCanceledException) when (_ct.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            Error = e.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task MoveToAsync(int index, bool movingBack)
    {
        if (!CanMove || index < 0 || index >= Steps.Count)
        {
            return;
        }

        WizardStep step = Steps[index];
        if (Current is not null && string.Equals(Current.Key, step.Key, StringComparison.Ordinal))
        {
            return;
        }

        _moving = true;
        OnPropertyChanged(nameof(CanMove));
        UpdateStepStates();
        try
        {
            // Любое движение между шагами снимает прежнюю страницу ошибки: она относилась к другому месту.
            Error = null;
            IsMovingBack = movingBack;
            Current = step;
            Step = step.ViewModel;
            MaxReached = Math.Max(MaxReached, index);

            try
            {
                await step.ViewModel.OnEnterAsync(_ct);
            }
            catch (OperationCanceledException) when (_ct.IsCancellationRequested)
            {
            }
            catch (Exception e)
            {
                // Сбой загрузки данных шага не должен ронять приложение: показываем ошибку и оставляем на месте.
                Error = e.Message;
            }
        }
        finally
        {
            _moving = false;
            OnPropertyChanged(nameof(CanMove));
            UpdateStepStates();
        }
    }

    /// <summary>Пересобирает состав шагов, оставляя текущий, если его ключ ещё в списке.</summary>
    private void RebuildSteps()
    {
        Steps = BuildSteps();
        MaxReached = Math.Clamp(MaxReached, 0, Math.Max(0, Steps.Count - 1));
        if (Current is not null)
        {
            Current = Steps.FirstOrDefault(s => s.Key == Current.Key);
        }

        UpdateStepStates();
        NotifyLayout();
    }

    private void OnSourceDraftPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_stepsReady || Steps.Count == 0)
        {
            return;
        }

        InvalidateForwardNavigation();
    }

    private void OnDraftPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ChannelDraft.OriginalPath):
                OnPropertyChanged(nameof(IsEditing));
                OnPropertyChanged(nameof(SubmitLabel));
                return;

            // Активный редактор меняется внутри общего шага источника;
            // зависимые шаги пересобираются, доступность вперёд сбрасывается.
            case nameof(ChannelDraft.Type) when _stepsReady:
                MaxReached = 0;
                RebuildSteps();
                OnPropertyChanged(nameof(SourceTypeBadge));

                // Смена источника требует повторной проверки с первого шага.
                if (Current is null || CurrentIndex > 0)
                {
                    _ = MoveToAsync(0, false);
                }

                return;
        }
    }

    private int IndexOfKey(string key)
    {
        for (var i = 0; i < Steps.Count; i++)
        {
            if (string.Equals(Steps[i].Key, key, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }

    private void NotifyLayout()
    {
        OnPropertyChanged(nameof(Steps));
        OnPropertyChanged(nameof(CurrentIndex));
        OnPropertyChanged(nameof(IsFirstStep));
        OnPropertyChanged(nameof(IsLastStep));
        OnPropertyChanged(nameof(ProgressPercent));

        // Значок типа источника в шапке: в правке черновик наполняется уже после того, как view
        // начала читать это свойство, поэтому без уведомления значок остался бы пустым.
        OnPropertyChanged(nameof(SourceTypeBadge));
    }
}
