using System.Drawing;
using CommunityToolkit.Mvvm.ComponentModel;
using NtStreamer.Client.Core.Helpers;
using NtStreamer.Client.Core.Models.Storage;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Core.Models.Channels;

/// <summary>
/// Черновик источника «файл из хранилища»: выбранный файл и его перекодирование. Оно живёт здесь, а
/// не на черновике канала, потому что принадлежит файлу - генератору свой блок transcoding не к чему.
/// </summary>
public sealed partial class FileSourceDraft : ObservableObject, ISourceDraft
{
    /// <summary>Выбранный файл хранилища; без него источника нет.</summary>
    [ObservableProperty]
    public partial StorageFileItem? File { get; set; }

    /// <summary>Настройки перекодирования; выключенный блок в конфиг не попадает.</summary>
    public TranscodeDraft Transcode { get; } = new();

    // Перекодирование здесь не проверяется: у него свой шаг, и правила блока не должны всплывать там,
    // где пользователь про них ещё ничего не решал.
    public string? Validate()
    {
        return File is null ? "Выберите файл из медиахранилища." : null;
    }

    public SourceConfig BuildConfig(string path, bool enabled, ServerTranscodeSupport support)
    {
        Size? source = VideoSizePreview.SourceSize(File?.File);
        return new FileSourceConfig
        {
            Path = path,
            Enabled = enabled,
            StorageFileId = File?.Id ?? throw new InvalidOperationException("Файл источника не выбран."),
            Transcoding = Transcode.Build(support, source?.Width, source?.Height)
        };
    }

    public void LoadFrom(SourceConfig source, UploadFileResponse? storageFile)
    {
        if (source is not FileSourceConfig file)
        {
            throw new ArgumentException($"Черновику файла не подходит конфиг {source.GetType().Name}.",
                nameof(source));
        }

        // Файл могли удалить: без снимка его описания нет, и шаг источника попросит выбрать новый.
        File = storageFile is null ? null : new StorageFileItem(storageFile);
        Transcode.Load(file.Transcoding);
    }

    public void ResetToDefaults()
    {
        File = null;
        Transcode.Reset();
    }

    public string? SuggestPath()
    {
        return File is null ? null : ChannelPathValidator.Suggest(File.Name);
    }
}
