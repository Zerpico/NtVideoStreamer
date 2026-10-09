using CommunityToolkit.Mvvm.ComponentModel;
using NtStreamer.Client.Core.Models.Channels;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Ui.ViewModels.Pages.ChannelWizard;

/// <summary>
/// Шаг имени канала: как канал будет называться и запускать ли его сразу. Имя канала - это его путь
/// в адресе потока, поэтому проверяется оно здесь, а не при отправке: сервер ответит 400, но узнать,
/// что имя занято служебной страницей или таким каналом уже есть, дешевле до нажатия «Создать канал».
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Name"/> - зеркало <see cref="WizardStepViewModel.Draft"/>.Path: черновик переживает
/// ходьбу по шагам, а поле ввода живёт только пока шаг открыт, поэтому при входе имя копируется
/// из черновика. При создании изменения пишутся обратно, при правке путь фиксирован.
/// </para>
/// <para>
/// Занятость имени проверяется по списку каналов, полученному при входе на шаг. Это удобство, а не
/// защита: список мог устареть, пока мастер был открыт, - последнее слово за сервером.
/// </para>
/// </remarks>
public sealed partial class IdentityStepViewModel : WizardStepViewModel
{
    /// <summary>Имена каналов на сервере; null - список не получен, проверке на занятость ловить нечего.</summary>
    private IReadOnlyList<string>? _taken;

    public IdentityStepViewModel(ChannelWizardViewModel wizard)
        : base(wizard)
    {
    }

    public override string Title => "Канал";

    /// <summary>Имя канала; каждое изменение уходит в черновик и перепроверяется.</summary>
    [ObservableProperty]
    public partial string? Name { get; set; }

    /// <summary>Подпись переключателя запуска: при создании канал ещё не существует, при правке - существует.</summary>
    public string EnabledLabel => Draft.IsNew ? "Запустить сразу" : "Канал включён";

    /// <summary>Что меняет выключенный канал - в создании и в правке это разные вещи.</summary>
    public string EnabledHint => Draft.IsNew
        ? "Снимите, если канал нужен пока только как заготовка: он появится в списке выключенным и запустится вручную."
        : "Выключенный канал не отдаёт поток подписчикам, но его настройки остаются на сервере.";

    /// <summary>Путь существующего канала можно копировать, но нельзя менять.</summary>
    public bool IsPathReadOnly => !Draft.IsNew;

    /// <summary>
    /// Имя в том виде, в каком оно уйдёт на сервер; null - вводить нечего или приведение ничего не меняет.
    /// Показывается только когда отличается от набранного: лишняя подпись под полем шумит.
    /// </summary>
    public string? PathPreview
    {
        get
        {
            if (IsPathReadOnly) return null;
            string normalized = ChannelPathValidator.Normalize(Name);
            return normalized.Length == 0 || normalized == Name ? null : normalized;
        }
    }

    partial void OnNameChanged(string? value)
    {
        if (IsPathReadOnly)
        {
            if (value != Draft.OriginalPath) Name = Draft.OriginalPath;
            return;
        }

        Draft.Path = value;
        CheckName(nag: false);
        OnPropertyChanged(nameof(PathPreview));
    }

    public override async Task OnEnterAsync(CancellationToken cancellationToken)
    {
        OnPropertyChanged(nameof(IsPathReadOnly));
        OnPropertyChanged(nameof(EnabledLabel));
        OnPropertyChanged(nameof(EnabledHint));
        if (IsPathReadOnly)
        {
            Name = Draft.OriginalPath;
            Errors.Clear();
            StepError = null;
            OnPropertyChanged(nameof(PathPreview));
            return;
        }

        // Имя предлагают из файла только при создании.
        Draft.SuggestPathFromFile();
        Name = Draft.Path;

        await LoadTakenAsync(cancellationToken);
        CheckName(nag: false);
    }

    protected override string? ValidateStep()
    {
        // Пустое имя на «Далее» говорит о себе: живьём, по мере набора, поле молчит - печатают ещё.
        if (!IsPathReadOnly) CheckName(nag: true);
        return null;
    }

    /// <summary>Проверяет набранное имя: символы, длину, служебные маршруты и уже существующие каналы.</summary>
    private void CheckName(bool nag)
    {
        if (!nag && string.IsNullOrWhiteSpace(Name))
        {
            Errors.Set(nameof(Name), null);
            return;
        }

        if (!ChannelPathValidator.TryValidate(Name, out string path, out string? error))
        {
            Errors.Set(nameof(Name), error);
            return;
        }

        Errors.Set(nameof(Name),
            _taken is not null && ChannelPathValidator.IsTaken(path, _taken, Draft.OriginalPath)
                ? $"Канал «{path}» уже существует."
                : null);
    }

    /// <summary>
    /// Обновляет список занятых имён. Отказ не блокирует шаг: сервер проверит имя сам, а полоса
    /// объяснит, почему проверка на этом шаге неполная.
    /// </summary>
    private async Task LoadTakenAsync(CancellationToken cancellationToken)
    {
        try
        {
            IReadOnlyList<ChannelInfoResponse> channels = await Wizard.Client.GetChannelsAsync(cancellationToken);
            _taken = channels.Select(static c => c.Path).ToArray();
            StepError = null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            _taken = null;
            StepError = $"Не удалось получить список каналов: {e.Message}";
        }
    }
}
