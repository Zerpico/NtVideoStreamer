using CommunityToolkit.Mvvm.ComponentModel;
using NtStreamer.Client.Core.Models.Channels;

namespace NtStreamer.Client.Ui.ViewModels.Pages.ChannelWizard;

/// <summary>
/// Шаг выбора типа источника. Единственный шаг, состав которого мастер не знает заранее: выбор здесь
/// определяет, будут ли шаги перекодирования и чем является шаг источника.
/// </summary>
/// <remarks>
/// В режиме правки этот шаг не показывается - тип у канала уже есть, и менять его значит молча потерять
/// часть настроек (перекодирование при уходе на генератор). Тип в правке виден значком в шапке.
/// </remarks>
public sealed partial class SourceTypeStepViewModel : WizardStepViewModel
{
    public SourceTypeStepViewModel(ChannelWizardViewModel wizard, IReadOnlyList<SourceTypeOption> options)
        : base(wizard)
    {
        Options = options;

        // Уже выбранный тип (возврат назад по крошкам) показывает отмеченную карточку. SetType внутри
        // черновика guard'ит совпадение, так что этот присваивание ничего не сбрасывает.
        Selected = wizard.Catalog.Find(wizard.Draft.Type);
    }

    /// <summary>Каталог типов источника; порядок и состав шагов задаёт он же.</summary>
    public IReadOnlyList<SourceTypeOption> Options { get; }

    public override string Title => "Тип источника";

    /// <summary>Выбранный вариант; назначение сразу пишет тип в черновик.</summary>
    [ObservableProperty]
    public partial SourceTypeOption? Selected { get; set; }

    partial void OnSelectedChanged(SourceTypeOption? value)
    {
        Draft.SetType(value?.Type ?? ChannelSourceType.None);
    }

    protected override string? ValidateStep()
    {
        if (Selected is null)
        {
            Errors.Set(nameof(Selected), "Выберите, откуда брать видео.");
        }

        return null;
    }
}
