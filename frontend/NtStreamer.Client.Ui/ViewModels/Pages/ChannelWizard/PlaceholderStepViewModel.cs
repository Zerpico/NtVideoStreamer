namespace NtStreamer.Client.Ui.ViewModels.Pages.ChannelWizard;

/// <summary>
/// Заглушка шага каркаса мастера
/// </summary>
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

    protected override string? ValidateStep()
    {
        return _blocks ? $"«{Title}» — шаг ещё не сделан: это каркас мастера." : null;
    }
}
