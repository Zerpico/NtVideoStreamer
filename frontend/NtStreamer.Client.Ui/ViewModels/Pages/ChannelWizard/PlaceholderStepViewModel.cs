namespace NtStreamer.Client.Ui.ViewModels.Pages.ChannelWizard;

/// <summary>
/// Заглушка шага каркаса мастера: показывает, что шаг на этом месте есть, и - когда он ещё не сделан -
/// честно не пропускает дальше.
/// </summary>
/// <remarks>
/// Заблокирован именно проверкой, а не невидимой кнопкой, - так на каркасе видно, что гейтинг работает.
/// <paramref name="blocks"/> выключается там, где шаг отложен, но не должен мешать создавать канал
/// (перекодирование делается следующим этапом). Каждый настоящий шаг заменяет заглушку в
/// <see cref="ChannelWizardViewModel.BuildSteps"/> и удаляет свой шаблон из <c>ChannelWizardView.axaml</c>.
/// </remarks>
public sealed class PlaceholderStepViewModel : WizardStepViewModel
{
    private readonly bool _blocks;

    public PlaceholderStepViewModel(ChannelWizardViewModel wizard, string title, string hint, bool blocks = true)
        : base(wizard)
    {
        Title = title;
        Hint = hint;
        _blocks = blocks;
    }

    public override string Title { get; }

    /// <summary>Что на этом шаге появится - подпись вместо содержимого.</summary>
    public string Hint { get; }

    protected override string? ValidateStep() =>
        _blocks ? $"«{Title}» — шаг ещё не сделан: это каркас мастера." : null;
}
