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

    /// <summary>Неизменяемый путь канала; правка отправляется на него же.</summary>
    private string _originalPath = string.Empty;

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

        _originalPath = (context.Args as ChannelArgs)?.Path
                        ?? throw new InvalidOperationException(
                            $"Страница '{PageKey}' открывается с параметром {nameof(ChannelArgs)}.");
    }

    protected override async Task PrepareAsync(CancellationToken cancellationToken)
    {
        ChannelInfoResponse? channel = await Api.Client.GetChannelAsync(_originalPath, cancellationToken);
        if (channel is null)
        {
            throw new InvalidOperationException($"Канал «{_originalPath}» не найден.");
        }

        if (channel.Source is null)
        {
            throw new InvalidOperationException($"У канала «{_originalPath}» нет источника.");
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
        Title = $"Канал {_originalPath}";
    }

    protected override async Task SubmitCoreAsync(CancellationToken cancellationToken)
    {
        var original = _originalPath;
        ChannelInfoResponse? updated =
            await Api.Client.UpdateSourceAsync(original, Draft.BuildSourceConfig(), cancellationToken);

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
