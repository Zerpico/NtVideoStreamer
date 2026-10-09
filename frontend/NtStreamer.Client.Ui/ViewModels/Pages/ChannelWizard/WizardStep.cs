namespace NtStreamer.Client.Ui.ViewModels.Pages.ChannelWizard;

/// <summary>
/// Ключи шагов мастера. Постоянные: мастер запоминает пройденные по ключу, потому что при смене типа
/// источника состав шагов меняется и номера разъезжаются.
/// </summary>
public static class WizardStepKeys
{
    /// <summary>Выбор типа источника (только при создании - у канала он уже есть).</summary>
    public const string SourceType = "type";

    /// <summary>
    /// Настройки источника, когда тип ещё не выбран: шаг занимает место в крошках, но ни к файлу,
    /// ни к генератору не относится. Отдельный ключ, потому что после выбора типа шаг становится
    /// другим и переиспользовать его содержимое нельзя.
    /// </summary>
    public const string Source = "source";

    /// <summary>Настройки файла: выбор из хранилища и загрузка нового.</summary>
    public const string FileSource = "source-file";

    /// <summary>
    /// Параметры генератора. Ключ отдельный, а не общий с файлом: содержимое шага различается, и при
    /// смене типа источника мастер должен получить новый шаг, а не переиспользовать старый.
    /// </summary>
    public const string GeneratorSource = "source-generator";

    /// <summary>Перекодирование; у типа источника без него шаг не появляется.</summary>
    public const string Transcoding = "transcoding";

    /// <summary>Имя канала и его включение.</summary>
    public const string Identity = "identity";

    /// <summary>Просмотр того, что уйдёт на сервер.</summary>
    public const string Review = "review";
}

/// <summary>
/// Один шаг мастера: ключ, подпись для хлебных крошек и его содержимое.
/// </summary>
/// Состояние индикатора обновляется мастером; переходы сопоставляют шаги по ключу.
public sealed partial class WizardStep(string key, string title, WizardStepViewModel viewModel)
    : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
{
    public string Key { get; } = key;
    public string Title { get; } = title;
    public WizardStepViewModel ViewModel { get; } = viewModel;

    public FluentAvalonia.UI.Controls.FASymbol Icon => Key switch
    {
        WizardStepKeys.Transcoding => FluentAvalonia.UI.Controls.FASymbol.Settings,
        WizardStepKeys.Identity => FluentAvalonia.UI.Controls.FASymbol.Edit,
        WizardStepKeys.Review => FluentAvalonia.UI.Controls.FASymbol.View,
        _ => FluentAvalonia.UI.Controls.FASymbol.Video
    };

    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    public partial bool IsFirst { get; internal set; }

    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    public partial bool IsLast { get; internal set; }

    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    public partial int Number { get; internal set; }

    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    public partial bool IsCurrent { get; internal set; }

    // Доступность означает посещение, а не успешную валидацию или завершение шага.
    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    public partial bool IsAvailable { get; internal set; }
}
