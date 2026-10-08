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
/// <remarks>
/// Запись, а не класс: шаги сравниваются по значениям (хлебные крошки ищут текущий в списке), и
/// одинаковые ключи дают одинаковые записи.
/// </remarks>
public sealed record WizardStep(string Key, string Title, WizardStepViewModel ViewModel);
