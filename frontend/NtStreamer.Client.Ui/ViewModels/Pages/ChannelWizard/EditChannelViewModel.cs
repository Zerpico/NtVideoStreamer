using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Core.Models.Channels;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Ui.ViewModels.Pages.ChannelWizard;

/// <summary>
/// Мастер правки канала: <c>/channels/edit/{path}</c>. Тот же каркас и те же шаги, что при создании
/// </summary>
public sealed class EditChannelViewModel : ChannelWizardViewModel
{
    /// <summary>Ключ страницы: регистрация маршрута и ссылка из карточки канала.</summary>
    public const string PageKey = "channel-edit";

    /// <summary>Путь правимого канала: его пишет <see cref="ChannelDraft.BeginEdit"/>, поэтому он есть.</summary>
    private string OriginalPath => Draft.OriginalPath
                                   ?? throw new InvalidOperationException(
                                       $"Страница '{PageKey}' открывается с параметром {nameof(ChannelArgs)}.");

    public EditChannelViewModel(ISourceTypeCatalog catalog, IDialogService dialogs, IFilePicker picker,
        IUiDispatcher ui)
        : base(catalog, dialogs, picker, ui)
    {
    }

    /// <summary>Тип источника в правке не выбирается - он уже записан на сервере.</summary>
    protected override bool HasSourceTypeStep => false;

    protected override void OnInitialize(PageContext context)
    {
        base.OnInitialize(context);

        Draft.BeginEdit((context.Args as ChannelArgs)?.Path
                        ?? throw new InvalidOperationException(
                            $"Страница '{PageKey}' открывается с параметром {nameof(ChannelArgs)}."));
    }

    protected override async Task PrepareAsync(CancellationToken cancellationToken)
    {
        string path = OriginalPath;
        ChannelInfoResponse? channel = await Api.Client.GetChannelAsync(path, cancellationToken);
        if (channel is null)
        {
            throw new InvalidOperationException($"Канал «{path}» не найден.");
        }

        if (channel.Source is null)
        {
            throw new InvalidOperationException($"У канала «{path}» нет источника.");
        }

        // Файл из хранилища могли удалить: без его описания даёт "файл не выбран", и шаг источника попросит выбрать новый
        UploadFileResponse? file = null;
        if (channel.Source is FileSourceConfig { StorageFileId: Guid id })
        {
            try
            {
                file = await Api.Client.GetStorageFileAsync(id, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                file = null;
            }
        }

        Draft.Seed(channel.Source, file);
        Title = $"Канал {path}";
    }

    protected override async Task SubmitCoreAsync(CancellationToken cancellationToken)
    {
        var original = OriginalPath;
        ChannelInfoResponse? updated =
            await Api.Client.UpdateSourceAsync(original, Draft.BuildSourceConfig(TranscodeSupport), cancellationToken);

        if (updated is null)
        {
            throw new InvalidOperationException($"Канал «{original}» не найден.");
        }

        var path = updated.Path;
        if (updated is { Enabled: true, IsActive: false })
        {
            Notifications.Warning("Изменения сохранены, но источник не запустился", path);
        }
        else
        {
            Notifications.Success("Канал обновлён", path);
        }

        Navigation.ReplaceCurrent(ChannelsViewModel.PageKey, new ChannelArgs(path));
    }
}
