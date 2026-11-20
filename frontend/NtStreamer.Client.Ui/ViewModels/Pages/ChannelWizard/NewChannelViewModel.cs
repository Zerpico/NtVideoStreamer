using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Core.Models.Channels;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Ui.ViewModels.Pages.ChannelWizard;

/// <summary>
/// Мастер нового канала: <c>/channels/new</c>. Начинается с шага типа источника и заканчивается POST /channels
/// </summary>
public sealed class NewChannelViewModel : ChannelWizardViewModel
{
    /// <summary>Ключ страницы: регистрация маршрута и ссылка из списка каналов.</summary>
    public const string PageKey = "channel-new";

    public NewChannelViewModel(ISourceTypeCatalog catalog, IDialogService dialogs, IFilePicker picker,
        IUiDispatcher ui)
        : base(catalog, dialogs, picker, ui)
    {
    }

    protected override async Task OnActivatedAsync(CancellationToken cancellationToken)
    {
        Title = "Новый канал";
        await base.OnActivatedAsync(cancellationToken);
    }

    protected override async Task SubmitCoreAsync(CancellationToken cancellationToken)
    {
        ChannelInfoResponse created =
            await Api.Client.AddSourceAsync(Draft.BuildSourceConfig(TranscodeSupport), cancellationToken);

        // Сервер проглатывает сбой запуска источника: канал создаётся, даже если продюсер не поднялся.
        if (created is { Enabled: true, IsActive: false })
        {
            Notifications.Warning("Канал создан, но источник не запустился", created.Path);
        }
        else
        {
            Notifications.Success("Канал создан", created.Path);
        }

        // Замена, а не переход: пройденный мастер не должен оставаться в истории, Back ведёт в список.
        Navigation.ReplaceCurrent(ChannelsViewModel.PageKey, new ChannelArgs(created.Path));
    }
}
