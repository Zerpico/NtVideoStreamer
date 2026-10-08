using CommunityToolkit.Mvvm.ComponentModel;
using NtStreamer.Client.Core.Helpers;
using NtStreamer.Client.Core.Models.Channels;

namespace NtStreamer.Client.Ui.ViewModels.Pages.ChannelWizard;

/// <summary>
/// Шаг просмотра: то, что уйдёт на сервер. Таблица собирается <see cref="ChannelConfigSummary"/> -
/// теми же строками, какими карточка показывает уже созданный канал, поэтому сверить «что я настроил»
/// можно с тем, что мастер покажет после создания, до последнего слова.
/// </summary>
/// <remarks>
/// Строки пересобираются при каждом входе на шаг и перед проверкой: между входами данные могли
/// измениться на любом предыдущем шаге, а держать таблицу в актуальности подписками на черновик
/// дороже, чем собрать её заново (в ней четыре строки).
/// </remarks>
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
        Build();
        return Task.CompletedTask;
    }

    protected override string? ValidateStep()
    {
        Build();
        return _failure;
    }

    /// <summary>
    /// Собирает таблицу из черновика тем же кодом, каким <see cref="ChannelDraft.BuildSourceConfig"/>
    /// соберёт конфиг для отправки: расхождение между показанным и отправленным здесь исключено.
    /// </summary>
    private void Build()
    {
        string path = ChannelPathValidator.Normalize(Draft.Path);

        try
        {
            Rows =
            [
                SourceRow.Text("Имя канала", FormatName(path)),
                SourceRow.Text("Запуск", LaunchLabel()),
                .. ChannelConfigSummary.Build(Draft)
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

    /// <summary>Имя с указанием, что канал переименовывают: старый путь подписчикам станет недоступен.</summary>
    private string FormatName(string path)
    {
        if (path.Length == 0)
        {
            return "не задано";
        }

        return Draft.IsRenaming ? $"{Draft.OriginalPath} → {path}" : path;
    }

    /// <summary>Что значит включённый канал: при создании он ещё не работает, при правке - работает.</summary>
    private string LaunchLabel()
    {
        return Draft.Enabled
            ? Draft.IsNew ? "запустится сразу" : "включён"
            : Draft.IsNew ? "останется выключенным" : "выключен";
    }
}
