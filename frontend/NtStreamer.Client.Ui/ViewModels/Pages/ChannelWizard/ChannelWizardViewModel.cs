using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Core.Models.Channels;
using NtStreamer.SDK;

namespace NtStreamer.Client.Ui.ViewModels.Pages.ChannelWizard;

/// <summary>
/// Каркас мастера канала: состав шагов, переходы по ним, проверка шага перед уходом и отправка черновика.
/// Класс обслуживает и создание, и правку - различаются только наличие шага типа источника
/// (<see cref="HasSourceTypeStep"/>) и то, что делает отправка (<see cref="SubmitCoreAsync"/>).
/// </summary>
/// <remarks>
/// <para>
/// Шаги живут в мастере, а не в навигации: содержимое каждого шага - <see cref="WizardStepViewModel"/>,
/// созданный один раз и переиспользуемый при возврате назад, так что введённое не теряется. Состав шагов
/// зависит от типа источника, поэтому список пересобирается при его смене, а пройденное запоминается
/// ключом шага, а не его номером.
/// </para>
/// <para>
/// Страница не сохраняется между заходами (<c>keepAlive: false</c>): черновик тяжёлый - список файлов
/// хранилища, очередь загрузки, - а второй вход в мастер означает новый канал. Незавершённый черновик
/// подтверждается диалогом при выходе (<see cref="CancelAsync"/>).
/// </para>
/// </remarks>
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
    }

    /// <summary>Каталог типов источника: его порядок и <c>HasTranscodingStep</c> задают состав шагов.</summary>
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

    /// <summary>Системный выбор файла - у шага источника есть только одна кнопка «загрузить новый».</summary>
    internal IFilePicker Picker => _picker;

    /// <summary>Диалоги подтверждения (повторная загрузка уже лежащего файла).</summary>
    internal IDialogService Dialogs => _dialogs;

    /// <summary>Токен показа мастера: всё, что шаг тянет с сервера, отменяется вместе с ним.</summary>
    internal CancellationToken Token => _ct;

    /// <summary>Черновик канала - общие данные всех шагов.</summary>
    public ChannelDraft Draft { get; } = new();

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
    public bool CanMove => !IsBusy;

    /// <summary>Правка существующего канала, а не создание нового.</summary>
    public bool IsEditing => !Draft.IsNew;

    /// <summary>Подпись главной кнопки: «Создать канал» или «Сохранить».</summary>
    public string SubmitLabel => Draft.IsNew ? "Создать канал" : "Сохранить";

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

    /// <summary>
    /// Подготовка перед первым шагом: правка тянет канал и его файл. Один раз при открытии, до сборки
    /// шагов - наполненный черновик и определяет их состав.
    /// </summary>
    protected virtual Task PrepareAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Состав шагов для текущего типа источника.</summary>
    protected virtual IReadOnlyList<WizardStep> BuildSteps()
    {
        var steps = new List<WizardStep>(5);

        if (HasSourceTypeStep)
        {
            steps.Add(MakeStep(WizardStepKeys.SourceType, () => new SourceTypeStepViewModel(this, Catalog.Options)));
        }

        // Шаг источника зависит от выбранного типа, и ключ у каждого свой: переиспользовать содержимое
        // нельзя, а крошка «Генератор» при ещё не выбранном типе просто врала бы.
        string sourceKey = Draft.Type switch
        {
            ChannelSourceType.File => WizardStepKeys.FileSource,
            ChannelSourceType.Generator => WizardStepKeys.GeneratorSource,
            _ => WizardStepKeys.Source
        };

        steps.Add(MakeStep(sourceKey, () => sourceKey switch
        {
            WizardStepKeys.FileSource => new FileSourceStepViewModel(this),
            WizardStepKeys.GeneratorSource => new GeneratorStepViewModel(this),
            _ => new PlaceholderStepViewModel(this, "Источник",
                "Тип источника ещё не выбран - вернитесь на первый шаг.")
        }));

        if (Catalog.HasTranscodingStep(Draft.Type))
        {
            // Заглушка, которая не блокирует «Далее»: перекодирование настраивается следующим этапом,
            // а канал тем временем должен создаваться. С Enabled=false конфиг уходит без transcoding,
            // то есть файл отдаётся как есть.
            steps.Add(MakeStep(WizardStepKeys.Transcoding,
                () => new PlaceholderStepViewModel(this, "Перекодирование",
                    "Настройка перекодирования - следующий этап мастера. Пока файл уходит как есть: "
                    + "без блока transcoding сервер отдаёт контейнер, не перекодируя.",
                    blocks: false)));
        }

        steps.Add(MakeStep(WizardStepKeys.Identity, () => new IdentityStepViewModel(this)));
        steps.Add(MakeStep(WizardStepKeys.Review, () => new ReviewStepViewModel(this)));

        return steps;
    }

    protected override async Task OnActivatedAsync(CancellationToken cancellationToken)
    {
        _ct = cancellationToken;
        await PrepareAsync(cancellationToken);
        _stepsReady = true;
        RebuildSteps();
        await MoveToAsync(0, movingBack: false);
    }

    protected override void OnDisposed()
    {
        Draft.PropertyChanged -= OnDraftPropertyChanged;
        foreach (WizardStepViewModel step in _stepVms.Values)
        {
            step.Dispose();
        }

        _stepVms.Clear();
    }

    /// <summary>
    /// Шаг по ключу: содержимое создаётся один раз и переживает пересборку списка, поэтому введённое
    /// не теряется ни при смене типа источника, ни при ходьбе назад.
    /// </summary>
    protected WizardStep MakeStep(string key, Func<WizardStepViewModel> create)
    {
        if (!_stepVms.TryGetValue(key, out WizardStepViewModel? vm))
        {
            vm = create();
            _stepVms.Add(key, vm);
        }

        return new WizardStep(key, vm.Title, vm);
    }

    /// <summary>
    /// Переход вперёд по требованию самого шага (загрузили файл - шаг выполнен, идём дальше). Работает,
    /// только пока шаг остаётся текущим: если пользователь уже ушёл вперёд или назад, двигать мастер
    /// за него нельзя.
    /// </summary>
    internal Task MoveNextAsync(WizardStepViewModel step)
    {
        if (!ReferenceEquals(Current?.ViewModel, step) || !step.Validate())
        {
            return Task.CompletedTask;
        }

        return MoveToAsync(CurrentIndex + 1, movingBack: false);
    }

    [RelayCommand]
    private async Task NextAsync()
    {
        Error = null;

        // Ошибки остаются на шаге: «Далее» не пускает, пока шаг не пройден, и пользователь видит почему.
        if (Current is null || IsLastStep || !Current.ViewModel.Validate())
        {
            return;
        }

        await MoveToAsync(CurrentIndex + 1, movingBack: false);
    }

    [RelayCommand]
    private async Task BackAsync()
    {
        if (!IsFirstStep)
        {
            await MoveToAsync(CurrentIndex - 1, movingBack: true);
        }
    }

    /// <summary>
    /// Клик по хлебной крошке: пускает только туда, что уже пройдено (вперёд - через «Далее»). Принимает
    /// сам шаг, а не его номер: крошка привязана к элементу списка, и номер в разметку тащить незачем.
    /// </summary>
    [RelayCommand]
    private async Task GoToStepAsync(WizardStep? step)
    {
        int index = step is null ? -1 : IndexOfKey(step.Key);
        if (index >= 0 && index < Steps.Count && index <= MaxReached)
        {
            await MoveToAsync(index, movingBack: index < CurrentIndex);
        }
    }

    [RelayCommand]
    private async Task CancelAsync()
    {
        if (Draft.IsDirty)
        {
            bool leave = await _dialogs.ConfirmAsync("Покинуть мастер?",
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
        Error = null;

        for (int i = 0; i < Steps.Count; i++)
        {
            if (!Steps[i].ViewModel.Validate())
            {
                await MoveToAsync(i, movingBack: i < CurrentIndex);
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
        if (_moving || index < 0 || index >= Steps.Count)
        {
            return;
        }

        WizardStep step = Steps[index];
        if (Current is not null && string.Equals(Current.Key, step.Key, StringComparison.Ordinal))
        {
            return;
        }

        _moving = true;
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
        }
    }

    /// <summary>Пересобирает состав шагов, оставляя текущий, если его ключ ещё в списке.</summary>
    private void RebuildSteps()
    {
        Steps = BuildSteps();
        MaxReached = Math.Clamp(MaxReached, 0, Math.Max(0, Steps.Count - 1));
        NotifyLayout();
    }

    private void OnDraftPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ChannelDraft.OriginalPath):
                OnPropertyChanged(nameof(IsEditing));
                OnPropertyChanged(nameof(SubmitLabel));
                return;

            // Смена типа источника меняет состав шагов: шаг источника становится файловым или
            // генераторным, шаг перекодирования появляется или исчезает. Пройденное зануляется -
            // настройки прошлого типа на этих шагах уже не те.
            case nameof(ChannelDraft.Type) when _stepsReady:
                MaxReached = 0;
                RebuildSteps();
                OnPropertyChanged(nameof(SourceTypeBadge));

                // Текущий шаг мог выйти из состава (у нового типа своё содержимое) - возвращаемся на первый.
                if (Current is not null && IndexOfKey(Current.Key) < 0)
                {
                    _ = MoveToAsync(0, movingBack: false);
                }

                return;
        }
    }

    private int IndexOfKey(string key)
    {
        for (int i = 0; i < Steps.Count; i++)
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
