using System.ComponentModel;
using NtStreamer.Client.Core.Models.Channels;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Ui.ViewModels.Pages.ChannelWizard;

/// <summary> Шаг выбора имени канала и других подробностей </summary>
public sealed partial class IdentityStepViewModel : WizardStepViewModel
{
    /// <summary>Имена каналов на сервере; null - список не получен, проверке на занятость ловить нечего.</summary>
    private IReadOnlyList<string>? _taken;

    public IdentityStepViewModel(ChannelWizardViewModel wizard)
        : base(wizard)
    {
        // Своего поля для имени нет: привязка идёт в Draft.Path напрямую, зеркало разошлось бы с ним.
        Draft.PropertyChanged += OnDraftPropertyChanged;
    }

    public override string Title => "Канал";

    /// <summary>Параметр запуска: при создании канал ещё не существует, при правке - существует.</summary>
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
            if (IsPathReadOnly)
            {
                return null;
            }

            string normalized = ChannelPathValidator.Normalize(Draft.Path);

            return normalized.Length == 0 || normalized == Draft.Path ? null : normalized;
        }
    }

    protected override void DisposeCore()
    {
        Draft.PropertyChanged -= OnDraftPropertyChanged;
    }

    private void OnDraftPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ChannelDraft.Path))
        {
            return;
        }

        // О пустом имени говорится только на «Далее»: пока печатают, показывать нечего.
        CheckName(reportBlank: false);
        OnPropertyChanged(nameof(PathPreview));
    }

    public override async Task OnEnterAsync(CancellationToken cancellationToken)
    {
        // В правке путь неизменяем и проверять его нечем; ошибки прежнего входа снимаются, чтобы не
        // остались под полем, которое нельзя исправить.
        if (IsPathReadOnly)
        {
            Errors.Clear();
            StepError = null;
            return;
        }

        // Имя предлагают из данных выбранного источника, и только при создании.
        Draft.SuggestPath();
        CheckName(reportBlank: false);

        await LoadTakenAsync(cancellationToken);
        CheckName(reportBlank: false);
    }

    protected override string? ValidateStep()
    {
        // Пустое имя на "Далее" говорит о себе: живьём, по мере набора, поле молчит - печатают ещё.
        if (!IsPathReadOnly)
        {
            CheckName(reportBlank: true);
        }

        return null;
    }

    /// <summary>Проверяет набранное имя: символы, длину, служебные маршруты и уже существующие каналы.</summary>
    /// <param name="reportBlank">Пустое поле ловится только на «Далее»: при наборе говорить нечего.</param>
    private void CheckName(bool reportBlank)
    {
        const string key = nameof(ChannelDraft.Path);

        if (!reportBlank && string.IsNullOrWhiteSpace(Draft.Path))
        {
            Errors.Set(key, null);
            return;
        }

        if (!ChannelPathValidator.TryValidate(Draft.Path, out string path, out string? error))
        {
            Errors.Set(key, error);
            return;
        }

        Errors.Set(key, _taken is not null && ChannelPathValidator.IsTaken(path, _taken, Draft.OriginalPath)
            ? $"Канал «{path}» уже существует."
            : null);
    }

    /// <summary>
    /// Обновляет список занятых имён. Отказ не блокирует шаг: сервер проверит имя сам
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
