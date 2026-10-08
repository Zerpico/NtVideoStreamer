using CommunityToolkit.Mvvm.ComponentModel;
using NtStreamer.Client.Core.Models.Channels;

namespace NtStreamer.Client.Ui.ViewModels.Pages.ChannelWizard;

/// <summary>
/// База одного шага мастера. Сам шаг данных почти не хранит: всё, что переживает смену шага, лежит в
/// <see cref="Draft"/>, а шаг - это способ эти данные ввести и проверить.
/// </summary>
/// <remarks>
/// Проверка полей написана кодом, а не атрибутами <c>DataAnnotations</c> через
/// <see cref="CommunityToolkit.Mvvm.ComponentModel.ObservableValidator"/>. Причина: плагин валидации
/// Avalonia в 12-й версии по умолчанию выключен, так что ошибки полей всё равно пришлось бы выводить
/// самим - а значит атрибуты добавили бы слой (рефлексия + <c>INotifyDataErrorInfo</c> + разбор
/// <c>ValidationResult.MemberNames</c>) между правилом и тем, что видит пользователь. Здесь правило
/// сразу пишет в <see cref="Errors"/>, и межполевые проверки выглядят точно так же.
/// </remarks>
public abstract partial class WizardStepViewModel : ObservableObject, IDisposable
{
    private bool _disposed;

    protected WizardStepViewModel(ChannelWizardViewModel wizard)
    {
        ArgumentNullException.ThrowIfNull(wizard);
        Wizard = wizard;
    }

    /// <summary>Мастер, которому принадлежит шаг: через него шаг видит черновик и команды навигации.</summary>
    protected ChannelWizardViewModel Wizard { get; }

    /// <summary>
    /// Черновик канала - общие данные всех шагов, они переживают переход между ними. Публичный:
    /// привязки шагов идут прямо в его поля (<c>{Binding Draft.Path}</c>), а не в зеркала по шагу.
    /// </summary>
    public ChannelDraft Draft => Wizard.Draft;

    /// <summary>Подпись шага в хлебных крошках.</summary>
    public abstract string Title { get; }

    /// <summary>Ошибки полей шага, привязываются как <c>{Binding Errors[ИмяПоля]}</c>.</summary>
    public WizardStepErrors Errors { get; } = new();

    /// <summary>
    /// Одна ошибка на весь шаг: то, что нельзя повесить на отдельное поле (не выбран источник,
    /// разрешение задано наполовину) и что шагу не перепроверить самому. Показывается полосой
    /// над кнопками. Protected setter - им пользуется и <see cref="Validate"/>, и сам шаг, когда
    /// не смог поднять данные (сервер не отдал список файлов).
    /// </summary>
    [ObservableProperty]
    public partial string? StepError { get; protected set; }

    /// <summary>
    /// Вызывается при каждом входе на шаг. Переопределяется там, где данные тянутся с сервера и их
    /// не нужно держать в памяти, пока шаг не открыт.
    /// </summary>
    public virtual Task OnEnterAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Проверяет шаг целиком: сначала поля (<see cref="ValidateStep"/> заполняет <see cref="Errors"/>),
    /// затем межполевые правила. <see cref="Errors"/> очищаются перед проверкой - снятые ошибки не
    /// должны оставаться висеть.
    /// </summary>
    /// <returns>true - шаг пройден, можно идти дальше.</returns>
    public bool Validate()
    {
        Errors.Clear();
        StepError = ValidateStep();
        return StepError is null && !Errors.HasErrors;
    }

    /// <summary>
    /// Проверка шага: заполняет <see cref="Errors"/> по полям и возвращает межполевую ошибку либо null.
    /// </summary>
    protected virtual string? ValidateStep() => null;

    /// <summary>Освобождает то, что шаг держал сам (очередь загрузки, подписки).</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        DisposeCore();
        GC.SuppressFinalize(this);
    }

    /// <summary>Освобождение ресурсов шага; по умолчанию нечего освобождать.</summary>
    protected virtual void DisposeCore()
    {
    }
}
