using CommunityToolkit.Mvvm.ComponentModel;
using NtStreamer.Client.Core.Helpers;
using NtStreamer.Client.Core.Models.Channels;

namespace NtStreamer.Client.Ui.ViewModels.Pages.ChannelWizard;

public sealed partial class ReviewStepViewModel : WizardStepViewModel
{
    private string? _failure;

    public ReviewStepViewModel(ChannelWizardViewModel wizard)
        : base(wizard)
    {
    }

    public override string Title => "Просмотр";

    [ObservableProperty]
    public partial ChannelSource? Source { get; private set; }

    [ObservableProperty]
    public partial string PathText { get; private set; } = "";

    [ObservableProperty]
    public partial string LaunchText { get; private set; } = "";

    public string NextHint => Draft.IsNew
        ? "Проверьте и нажмите «Создать канал» - сервер сразу добавит источник и запустит его."
        : "Проверьте и нажмите «Сохранить» - сервер перезапишет настройки канала.";

    public override Task OnEnterAsync(CancellationToken cancellationToken)
    {
        Rebuild();
        return Task.CompletedTask;
    }

    protected override string? ValidateStep()
    {
        Rebuild();
        return _failure;
    }

    private void Rebuild()
    {
        var path = Draft.OriginalPath ?? ChannelPathValidator.Normalize(Draft.Path);
        PathText = PathLabel(path);
        LaunchText = LaunchLabel();

        try
        {
            var source = Draft.BuildSourceConfig(Wizard.TranscodeSupport);
            Source = ChannelSourceSummary.Build(source, Draft.FileSource.File?.File);
            _failure = null;
        }
        catch (InvalidOperationException e)
        {
            Source = null;
            _failure = e.Message;
        }
    }

    private static string PathLabel(string path)
    {
        return path.Length == 0 ? "не задано" : path;
    }

    private string LaunchLabel()
    {
        return Draft.Enabled
            ? Draft.IsNew ? "запустится сразу" : "включён"
            : Draft.IsNew
                ? "останется выключенным"
                : "выключен";
    }
}
