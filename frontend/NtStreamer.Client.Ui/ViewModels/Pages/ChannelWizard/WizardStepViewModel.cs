using CommunityToolkit.Mvvm.ComponentModel;
using NtStreamer.Client.Core.Models.Channels;

namespace NtStreamer.Client.Ui.ViewModels.Pages.ChannelWizard;

/// <summary> База одного шага мастера </summary>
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

    /// <summary> Одна ошибка на весь шаг </summary>
    [ObservableProperty]
    public partial string? StepError { get; protected set; }

    /// <summary>
    /// Вызывается при каждом входе на шаг.
    /// Переопределяется там, где данные тянутся с сервера и их не нужно держать в памяти, пока шаг не открыт.
    /// </summary>
    public virtual Task OnEnterAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    /// <summary> Проверяет шаг целиком </summary>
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
    protected virtual string? ValidateStep()
    {
        return null;
    }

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
