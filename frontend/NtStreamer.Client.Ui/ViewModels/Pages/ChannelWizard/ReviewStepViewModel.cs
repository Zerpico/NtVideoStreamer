using CommunityToolkit.Mvvm.ComponentModel;
using NtStreamer.Client.Core.Helpers;
using NtStreamer.Client.Core.Models.Channels;

namespace NtStreamer.Client.Ui.ViewModels.Pages.ChannelWizard;

/// <summary>
/// Шаг просмотра: то, что уйдёт на сервер. Таблица собирается <see cref="ChannelConfigSummary"/> - теми же строками,
/// какими карточка показывает уже созданный канал
/// </summary>
public sealed partial class ReviewStepViewModel : WizardStepViewModel
{
    /// <summary>Причина, по которой собирать было нечего; показывает её, а не молча пустую таблицу.</summary>
    private string? _failure;

    public ReviewStepViewModel(ChannelWizardViewModel wizard)
        : base(wizard)
    {
    }

    public override string Title => "Просмотр";

    /// <summary>Строки таблицы: имя канала, запуск, тип источника, сам источник и перекодирование.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<SourceRow> Rows { get; private set; } = [];

    /// <summary>Подпись под таблицей: что делать дальше.</summary>
    public string NextHint => Draft.IsNew
        ? "Проверьте и нажмите «Создать канал» - сервер сразу добавит источник и запустит его."
        : "Проверьте и нажмите «Сохранить» - сервер перезапишет настройки канала.";

    public override Task OnEnterAsync(CancellationToken cancellationToken)
    {
        RebuildRows();
        return Task.CompletedTask;
    }

    protected override string? ValidateStep()
    {
        RebuildRows();
        return _failure;
    }

    /// <summary>
    /// Пересобирает строки таблицы из черновика тем же кодом, каким <see cref="ChannelDraft.BuildSourceConfig"/>
    /// соберёт конфиг для отправки: расхождение между показанным и отправленным здесь исключено.
    /// </summary>
    private void RebuildRows()
    {
        var path = Draft.OriginalPath ?? ChannelPathValidator.Normalize(Draft.Path);

        try
        {
            Rows =
            [
                SourceRow.Text("Путь канала", PathLabel(path)),
                SourceRow.Text("Запуск", LaunchLabel()),
                .. ChannelConfigSummary.Build(Draft.BuildSourceConfig(Wizard.TranscodeSupport), Draft.FileSource.File?.File)
            ];
            _failure = null;
        }
        catch (InvalidOperationException e)
        {
            // Источник ещё не выбран: конфиг собрать нечем, таблицы нет.
            Rows = [];
            _failure = e.Message;
        }
    }

    /// <summary>Подпись пути для таблицы: пустому пути - «не задано», иначе он же сам.</summary>
    private static string PathLabel(string path)
    {
        return path.Length == 0 ? "не задано" : path;
    }

    /// <summary>Что значит включённый канал: при создании он ещё не работает, при правке - работает.</summary>
    private string LaunchLabel()
    {
        return Draft.Enabled
            ? Draft.IsNew ? "запустится сразу" : "включён"
            : Draft.IsNew
                ? "останется выключенным"
                : "выключен";
    }
}
